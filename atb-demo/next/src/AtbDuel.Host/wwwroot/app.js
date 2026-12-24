"use strict";

const API = {
  meta: "/api/meta",
  state: "/api/state",
  newGame: "/api/new",
  intent: "/api/intent",
  draft: "/api/draft",
  preparation: "/api/preparation",
  createCharacter: "/api/collection/create",
  replay: "/api/replay",
  handoff: "/api/handoff",
  exportTranscript: "/api/session/export",
  importTranscript: "/api/session/import",
};

const UNIT_NAMES = {
  1: "青衫客",
  2: "白袍客",
  3: "赤霞客",
  4: "玄衣客",
  5: "墨袍客",
  6: "霜刃客",
};

const EVENT_LABELS = {
  RoundStarted: "回合开始",
  TickAdvanced: "时间推进",
  ReadySelected: "就绪选择",
  PendingCancelled: "待行动取消",
  ActionConsumed: "行动消耗",
  ActionStepExecuted: "行动步骤",
  ActionSkipped: "行动跳过",
  DamageDealt: "伤害",
  Healed: "治疗",
  UnitDied: "单位倒下",
  UnitsSwapped: "换位",
  UnitMoved: "移动到空位",
  WeaponSwitched: "切换武器",
  WeaponConsumed: "武器消耗",
  OrderActionResolved: "订单行动",
  OrderStageReached: "订单阶段",
  AssemblyChanged: "装配变化",
  RoundEnded: "回合结束",
  UnitRemoved: "单位离场",
  UnitAdvanced: "单位前移",
  GameEnded: "对局结束",
};

const STATUS_LABELS = {
  Setup: "准备",
  Active: "进行中",
  Paused: "暂停",
  Completed: "已结束",
  Closed: "已关闭",
  Faulted: "故障隔离",
};

const OUTCOME_LABELS = {
  Ongoing: "进行中",
  Player0Win: "你获胜",
  Player1Win: "对手获胜",
  Draw: "平局",
};

const MODULE_KINDS = { Producer: "生产器", Workbench: "工作台", Order: "订单" };

const DRAFT_REJECT_LABELS = {
  SessionNotActive: "会话不在可行动状态",
  NoPendingActor: "当前没有待行动单位",
  NotYourTurn: "还没有轮到你",
  DraftNotOpen: "草稿不存在或已失效",
  DraftNotOwned: "这不是你的草稿",
  InvalidDepth: "回退位置无效",
  MalformedStep: "行动步骤无效",
  SeatNotBound: "座位未绑定",
  NotAuthorized: "未授权这样做",
  MalformedRequest: "草稿请求格式无效",
  UnknownOperation: "未知的草稿操作",
  EmptyDraft: "空草稿不能确认",
};

let state = null;
let busy = false;
let apiVersion = "-";
let lastSeed = null;
let handoff = null;
let prepNotice = "";
let prepActiveTab = "roster";
let battleActiveTab = "battle";
let prepEditing = {};
let formationEditing = {};
let orderTargets = {};
let skillTargets = {};
let replayDocument = null;
let metaInfo = null;

function currentOwnSide() {
  return state?.activeSeat ?? "Player0";
}

function sideName(side) {
  return side === "Player0" ? "玩家一" : side === "Player1" ? "玩家二" : String(side ?? "");
}

const EXECUTION_STATE_LABELS = ["已创建", "已锁罐", "就绪", "等待工作台", "作业中", "门控", "已交付", "已中止", "失败", "提交故障"];
const ORDER_STAGE_LABELS = {
  Created: "已创建",
  Locked: "已锁罐",
  Ready: "就绪",
  WaitingBench: "等待工作台",
  Operating: "作业中",
  Gate: "门控",
  Delivered: "已交付",
  Aborted: "已中止",
  Failed: "失败",
  Faulted: "提交故障",
};

function orderStageLabel(value) {
  if (value == null || value === "") return "-";
  return ORDER_STAGE_LABELS[value] ?? String(value);
}

function metaModeText() {
  if (!metaInfo) return "-";
  return metaInfo.hotSeat ? "双人热座战斗" : "PvE（对手 AI）";
}

function updateMetaDisplay() {
  const content = $("metaContent");
  const mode = $("metaMode");
  if (content) content.textContent = metaInfo?.content?.contentVersion ?? "-";
  if (mode) {
    mode.textContent = metaModeText();
    mode.className = "pill accent" + (!metaInfo ? "" : metaInfo.hotSeat ? " hot" : " pve");
    if (metaInfo) {
      mode.title = [metaInfo.title, metaInfo.scenario, metaInfo.note].filter(Boolean).join(" · ");
    }
  }
}

function liquidLabel(value) {
  return value === 1 ? "阴液" : value === 2 ? "阳液" : "无液";
}

function producerOutputLabel(value) {
  return value === 2 || value === "EmptyJar" ? "空罐" : value === 1 || value === "Jar" ? "预装罐" : "散装液";
}

function capacityLabel(value) {
  return value === 2147483647 ? "∞（未设限）" : String(value);
}

const PREP_REJECT_LABELS = {
  None: "无",
  NotCurrentSeat: "现在不是这个席位的编成阶段",
  RosterLocked: "阵容已经锁定",
  NotReady: "还未满足开战条件",
  InvalidSlot: "槽位无效",
  UnknownRole: "角色不存在",
  UnknownWeapon: "武器不存在",
  WeaponNotAllowed: "该角色不能使用这把武器",
  DuplicateRole: "同一席不能重复使用角色",
  UnknownCharacter: "找不到该角色个体或它不属于当前玩家",
  DuplicateCharacter: "同一个角色个体不能在本局重复上场",
  CharacterRoleMismatch: "角色个体与所选角色模板不匹配",
  DuplicateWeapon: "同一角色的当前武器与备用武器不能相同",
  CellOutOfRange: "格位超出本席范围",
  CellOccupied: "格位已被本席其他单位占用",
  PositionUnassigned: "有参战角色尚未安排战场位置",
  IncompleteRoster: "至少需要一名角色才能锁定",
  StaleRevision: "编成状态已变化，请按最新显示重试",
  AlreadyConsumed: "编成已经用于本局，不能再修改",
  InvalidLoadout: "整备配置不合法：请检查生产器/工作台参数、形状与液性、技能订单需求及槽位容量",
};

const $ = (id) => document.getElementById(id);

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = String(text);
  return node;
}

function button(label, onClick, className) {
  const node = el("button", className || "", label);
  node.type = "button";
  node.addEventListener("click", onClick);
  return node;
}

function setNotice(message, ok = false) {
  const box = $("notice");
  if (!box) return;
  if (!message) {
    box.className = "toast hidden";
    box.textContent = "";
    return;
  }
  box.textContent = message;
  box.className = "toast" + (ok ? " ok" : "");
  box.classList.remove("hidden");
  clearTimeout(setNotice._timer);
  setNotice._timer = setTimeout(() => {
    if (box.textContent === message) box.className = "toast hidden";
  }, ok ? 3200 : 5600);
}

async function requestJson(url, body) {
  const response = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body ?? {}),
  });
  if (!response.ok) {
    throw new Error("HTTP " + response.status);
  }
  return response.json();
}

async function fetchReadOnlyReplay() {
  const response = await fetch(API.replay);
  if (response.ok) return response.json();
  let detail = "HTTP " + response.status;
  try {
    const error = await response.json();
    if (error?.error) detail += " · " + error.error;
  } catch {
    // Keep the status-only error.
  }
  throw new Error(detail);
}

function downloadReplay(documentValue) {
  const blob = new Blob([JSON.stringify(documentValue, null, 2)], { type: "application/json;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = `atb-duel-readonly-replay-seed-${state?.seed ?? "unknown"}.json`;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

async function exportReadOnlyReplay() {
  try {
    const exported = await fetchReadOnlyReplay();
    downloadReplay(exported);
    showNoticeForCurrentSurface("已导出只读回放 JSON（仅查看，不含导入入口）。", true);
  } catch (error) {
    showNoticeForCurrentSurface("导出回放失败：" + error.message);
  }
}

async function handoffSeat() {
  if (busy) return;
  busy = true;
  try {
    const next = await requestJson(API.handoff, {});
    state = next;
    lastSeed = state.seed ?? lastSeed;
    setNotice("");
    render();
  } catch (error) {
    setNotice("交接失败：" + error.message);
  } finally {
    busy = false;
  }
}

async function submitIntent(payload) {
  if (busy) return;
  busy = true;
  try {
    const result = await requestJson(API.intent, payload);
    state = result.state;
    render();
    if (!result.ack.accepted) {
      const reject = result.ack.reject ? String(result.ack.reject) : "Rejected";
      const action = result.ack.actionReject
        ? ` / ${result.ack.actionReject.code}${
            result.ack.actionReject.stepIndex >= 0 ? `（步骤 ${result.ack.actionReject.stepIndex + 1}）` : ""
          }`
        : "";
      setNotice(`意图被拒绝：${reject}${action}`);
    } else {
      setNotice("");
    }
  } catch (error) {
    setNotice("请求失败：" + error.message);
  } finally {
    busy = false;
  }
}

function rejectDescription(reject, actionReject) {
  const rejectText = reject ? String(reject) : "Rejected";
  if (!actionReject) return rejectText;
  const step = actionReject.stepIndex >= 0 ? `（步骤 ${actionReject.stepIndex + 1}）` : "";
  return `${rejectText} / ${actionReject.code}${step}`;
}

async function submitDraft(payload) {
  if (busy) return null;
  busy = true;
  try {
    const result = await requestJson(API.draft, payload);
    state = result.state;
    render();
    if (result.reject) {
      const label = DRAFT_REJECT_LABELS[result.reject] ?? String(result.reject);
      const action = result.actionReject?.code ? ` / ${rejectDescription(null, result.actionReject)}` : "";
      setNotice(`草稿被拒绝：${label}（${result.reject}）${action}`);
    } else if (result.ack && !result.ack.accepted) {
      setNotice(`确认被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}（草稿仍保留）`);
    } else if (!result.accepted) {
      setNotice(`草稿被拒绝：${rejectDescription(null, result.actionReject)}`);
    } else {
      setNotice("");
    }
    return result;
  } catch (error) {
    setNotice("草稿请求失败：" + error.message);
    return null;
  } finally {
    busy = false;
  }
}

async function appendDraftStep(step) {
  if (busy) return;
  if (state?.draft) {
    await submitDraft({ operation: "AppendStep", draftId: state.draft.draftId, step });
    return;
  }
  const opened = await submitDraft({ operation: "Open" });
  if (!opened?.accepted || !opened.state?.draft) return;
  await submitDraft({ operation: "AppendStep", draftId: opened.state.draft.draftId, step });
}

async function rollbackDraft(depth) {
  if (busy || !state?.draft) return;
  await submitDraft({ operation: "Rollback", draftId: state.draft.draftId, depth });
}

async function cancelDraft() {
  if (busy || !state?.draft) return;
  await submitDraft({ operation: "Cancel", draftId: state.draft.draftId });
}

async function confirmDraft() {
  if (busy || !state?.draft) return;
  await submitDraft({ operation: "Confirm", draftId: state.draft.draftId });
}

function submitPlan(steps) {
  return submitIntent({ kind: "SubmitPlan", plan: { steps } });
}

function ownUnit(view = state?.view, unitId = null) {
  const units = view?.ownUnits ?? [];
  if (unitId != null) return units.find((u) => u.unitId === unitId) ?? null;
  const pending = units.find((u) => u.unitId === view?.battle?.pendingUnitId);
  return pending ?? units.find((u) => !u.dead) ?? units[0] ?? null;
}

function unitName(unitId) {
  const unit = (state?.view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  return unit?.roleName ?? UNIT_NAMES[unitId] ?? "单位 " + unitId;
}

function draftOwnUnit(view = state?.view) {
  const units = view?.ownUnits ?? [];
  return units.find((u) => u.unitId === state?.draft?.actorUnitId) ?? null;
}

function unitRef(unitId) {
  const unit = (state?.view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  return unit ? `${unit.roleName ?? UNIT_NAMES[unitId] ?? "单位"} #${unitId}` : `单位 #${unitId}`;
}

function formatEvent(event) {
  const parts = [];
  if (event.unitId != null) parts.push(unitRef(event.unitId));
  if (event.targetUnitId != null) parts.push(`→ ${unitRef(event.targetUnitId)}`);
  if (event.amount != null) parts.push(`数值 ${event.amount}`);
  if (event.beforeHp != null && event.afterHp != null) parts.push(`HP ${event.beforeHp}→${event.afterHp}`);
  if (event.fromCell != null && event.toCell != null) parts.push(`格位 ${event.fromCell}→${event.toCell}`);
  if (event.round != null) parts.push(`回合 ${event.round}`);
  if (event.worldTick != null) parts.push(`tick ${event.worldTick}`);
  if (event.actionId) parts.push(`动作 ${event.actionId}`);
  if (event.kind === "ActionStepExecuted" && event.detail) {
    parts.push(`锁槽 ${LOCK_SLOT_LABELS[event.detail] ?? event.detail}`);
  } else if (event.kind === "OrderStageReached") {
    parts.push(`阶段状态 ${orderStageLabel(event.outcome)}`);
  } else if (event.outcome) {
    parts.push(`结果 ${OUTCOME_LABELS[event.outcome] ?? event.outcome}`);
  }
  if (event.orderId != null) parts.push(`订单 #${event.orderId}`);
  if (event.kind === "OrderActionResolved") {
    const owner = state?.view?.ownUnits?.find((unit) => unit.unitId === event.unitId);
    const readout = owner?.domain?.readouts?.find((item) => item.moduleId === event.orderId);
    if (readout?.skill) parts.push(`技能 ${readout.skill.name}`);
    if (event.outcome && event.outcome !== "Delivered") parts.push("未产生技能效果");
  }
  if (event.kind === "OrderStageReached") {
    if (event.schedulerTick != null) parts.push(`调度步 ${event.schedulerTick}`);
    if (event.stageIndex != null) parts.push(`阶段 ${event.stageIndex + 1} ${event.stageName ?? ""}${event.stageOk ? "（通过）" : "（未通过）"}`);
  }
  if (event.deliveredJars != null) parts.push(`交付 ${event.deliveredJars}/${event.totalJars ?? "?"}`);
  if (event.actualCost != null) parts.push(`实际消耗 ${event.actualCost}`);
  if (event.eventCount != null) parts.push(`宏内事件 ${event.eventCount}`);
  if (event.weaponId) parts.push(`武器 ${event.weaponId}`);
  if (event.otherWeaponId) parts.push(`备用 ${event.otherWeaponId}`);
  if (event.detail && event.kind !== "ActionStepExecuted") {
    const detailLabels = {
      RandomTie: "满格并列随机裁决",
      Order: "按行动条顺序",
      ExternalCommand: "外部指令",
      PendingActorChanged: "待行动者变化",
      ActionResolved: "行动结算",
      RoundStarted: "回合开始",
      TickAdvanced: "时间推进",
      UnitDied: "单位倒下",
      TargetChanged: "目标变化",
    };
    parts.push(detailLabels[event.detail] ?? event.detail);
  }
  if (event.rejectCode) parts.push(`拒绝 ${event.rejectCode}`);
  if (event.fromVersion != null && event.toVersion != null) parts.push(`版本 ${event.fromVersion}→${event.toVersion}`);
  if (event.causeSequence != null) parts.push(`起因 #${event.causeSequence}`);
  return parts.join(" · ");
}

function renderHeader() {
  const view = state.view;
  const battle = view.battle;
  updateMetaDisplay();
  $("metaApi").textContent = view.apiVersion;
  $("metaSeed").textContent = String(state.seed);
  const pill = $("statusPill");
  pill.textContent = STATUS_LABELS[view.status] ?? view.status;
  pill.className = "pill " + String(view.status).toLowerCase();
  $("roundInfo").textContent = `回合 ${battle.round}`;
  $("tickInfo").textContent = `tick ${battle.worldTick}`;
  $("phaseInfo").textContent = `阶段 ${battle.phase}`;
  const pendingText = state.pendingSeat ? ` · 待行动：${seatDisplayName(state.pendingSeat)}` : "";
  $("aiNote").textContent = state.hotSeat
    ? `双人热座 · 当前视角：${seatDisplayName(state.activeSeat ?? "Player0")}${pendingText}`
    : (state.aiNote ?? "");
  const canReplay = Boolean(state.view) && view.status !== "Setup";
  $("replayBtn").disabled = !canReplay;
  $("exportReplayBtn").disabled = !canReplay;
}

function renderBanner() {
  const banner = $("banner");
  const view = state.view;
  if (view.status === "Faulted") {
    banner.className = "banner loss";
    banner.textContent = "故障隔离：角色世界提交故障已被吸收为不可恢复终态（CommitFaulted）。本局不能继续推进、提交或采用草稿，只能查看只读回放或开始新局。";
    return;
  }
  if (view.status !== "Completed") {
    banner.className = "banner hidden";
    banner.textContent = "";
    return;
  }
  const outcome = view.battle.outcome;
  const ownSide = currentOwnSide();
  let label = OUTCOME_LABELS[outcome] ?? outcome;
  if (state.hotSeat) {
    label = outcome === "Player0Win" ? "玩家一获胜" : outcome === "Player1Win" ? "玩家二获胜" : label;
  }
  banner.className = "banner " + (outcome === "Player1Win" ? "loss" : outcome === "Draw" ? "draw" : "");
  banner.replaceChildren();
  banner.appendChild(el("div", "result-title", `对局结束：${label}`));
  const alive0 = view.battle.units.filter((u) => u.side === "Player0" && !u.dead).length;
  const alive1 = view.battle.units.filter((u) => u.side === "Player1" && !u.dead).length;
  const aliveText = state.hotSeat
    ? `存活 玩家一 ${alive0} / 玩家二 ${alive1}`
    : `存活 你 ${ownSide === "Player0" ? alive0 : alive1} / 对手 ${ownSide === "Player0" ? alive1 : alive0}`;
  banner.appendChild(
    el(
      "div",
      "result-stats",
      `回合 ${view.battle.round} · tick ${view.battle.worldTick} · ${aliveText}`
    )
  );
  if (state.replayDigest) {
    const tiny = el("span", "tiny", `回放摘要（SHA-256）：${state.replayDigest}`);
    banner.appendChild(tiny);
  }
}

function renderUnits() {
  const root = $("units");
  root.replaceChildren();
  const battle = state.view.battle;
  const ordered = [...battle.units].sort((a, b) => a.unitId - b.unitId);
  for (const unit of ordered) {
    const mine = unit.side === currentOwnSide();
    const pending = battle.pendingUnitId === unit.unitId;
    const sideLabel = state.hotSeat ? sideName(unit.side) : mine ? "你" : "对手";
    const card = el("div", `unit ${unit.side === "Player0" ? "p0" : "p1"}${mine ? " own" : ""}${pending ? " pending" : ""}${unit.dead ? " dead" : ""}`);

    const head = el("div", "unit-head");
    const left = el("div");
    left.appendChild(el("div", "unit-name", `${sideLabel} · ${unit.roleName ?? unitName(unit.unitId)}`));
    left.appendChild(el("div", "unit-tag", `单位 ${unit.unitId} · 格位 ${unit.cell}`));
    head.appendChild(left);
    const badges = el("div");
    if (pending) badges.appendChild(el("span", "badge pending", "待行动"));
    if (unit.dead) badges.appendChild(el("span", "badge dead", "倒下"));
    if (unit.acted && !unit.dead) badges.appendChild(el("span", "badge", "已行动"));
    head.appendChild(badges);
    card.appendChild(head);

    const ratio = unit.maxHp > 0 ? Math.max(0, Math.min(1, unit.hp / unit.maxHp)) : 0;
    const bar = el("div", "hpbar");
    const fill = el("div", "hpfill" + (ratio <= 0.34 ? " low" : ""));
    fill.style.width = `${Math.round(ratio * 100)}%`;
    bar.appendChild(fill);
    card.appendChild(bar);
    const progressRatio = unit.tickTarget > 0 ? Math.max(0, Math.min(1, unit.progress / unit.tickTarget)) : 0;
    const progressBar = el("div", "atbbar");
    const progressFill = el("div", "atbfill" + (pending ? " ready" : ""));
    progressFill.style.width = `${Math.round(progressRatio * 100)}%`;
    progressBar.appendChild(progressFill);
    progressBar.title = `行动条进度 ${unit.progress}/${unit.tickTarget}`;
    card.appendChild(progressBar);

    const grid = el("div", "unit-grid");
    const add = (label, value) => {
      const cell = el("div");
      cell.append(label + " ");
      cell.appendChild(el("b", "", value));
      grid.appendChild(cell);
    };
    add("HP", `${unit.hp}/${unit.maxHp}`);
    add("进度", `${unit.progress}/${unit.tickTarget}`);
    add("当前武器", unit.currentWeaponId ?? "无");
    add("备用", unit.hasHiddenReserve ? "存在（未揭示）" : "无");
    if (unit.revealedWeaponIds?.length) {
      add("已揭示", unit.revealedWeaponIds.join(", "));
    } else {
      add("已揭示", "—");
    }
    card.appendChild(grid);
    root.appendChild(card);
  }
}

function renderDomain() {
  const root = $("domain");
  root.replaceChildren();
  appendOwnDomains(root, state.view);
}

function appendOwnDomains(root, view) {
  const units = [...(view.ownUnits ?? [])].sort((a, b) => a.unitId - b.unitId);
  if (!units.length) {
    root.appendChild(el("div", "muted", "无己方域投影。"));
    return;
  }
  for (const own of units) {
    const stateText = own.domain?.frozenReason === "unit-died"
      ? "已倒下（域冻结）"
      : own.domain?.frozen ? "已冻结"
        : own.unitId === view.battle.pendingUnitId ? "待行动" : "观察中";
    root.appendChild(
      el("div", "domain-unit-title", `单位 ${own.unitId} · ${unitName(own.unitId)} · ${stateText}`)
    );
    appendDomain(root, view, own);
  }
}

function appendDomain(root, view, own = ownUnit(view)) {
  if (!own) {
    root.appendChild(el("div", "muted", "无己方域投影。"));
    return;
  }
  const domain = own.domain;
  const rows = [
    ["域身份", `DomainId ${domain.domainId}（与单位身份对齐）`],
    ["装配版本", String(domain.assemblyVersion)],
    ["域内世界 tick", String(domain.lastWorldTick)],
    ["后端版本", String(domain.backendVersion)],
    ["冻结", domain.frozen ? `是（${domain.frozenReason ?? "-"}）` : "否"],
    ["角色实例", own.roleInstanceId ?? "—"],
    ["当前武器实例", `${own.currentWeaponId ? weaponName(own.currentWeaponId) : "无"} · ${own.currentWeaponInstanceId ?? "—"}`],
    ["备用武器实例", `${own.reserveWeaponId ? weaponName(own.reserveWeaponId) : "无"} · ${own.reserveWeaponInstanceId ?? "—"}`],
  ];
  for (const [label, value] of rows) {
    const row = el("div", "row");
    row.appendChild(el("span", "muted", label));
    row.appendChild(el("span", "", value));
    root.appendChild(row);
  }

  if (domain.world) {
    root.appendChild(el("div", "group-label", "四区资源流动 · 每只罐的身份 / 形状 / 液性"));
    appendResourceFlowBoard(root, domain.world);
  }

  appendSkillSlotSummary(root, own);
  appendSkillInstanceCatalog(root, own);

  root.appendChild(el("div", "group-label", "模块实例"));
  for (const module of domain.modules) {
    const row = el("div", "module");
    const left = el("span");
    left.appendChild(el("span", `dot ${module.installed && module.enabled ? "on" : "off"}`));
    left.appendChild(el("span", "", `${MODULE_KINDS[module.kind] ?? module.kind} · ${module.definitionId}`));
    row.appendChild(left);
    row.appendChild(el("span", "id", `#${module.moduleId}${module.installed && module.enabled ? "" : "（停用/未装）"}`));
    root.appendChild(row);
    const parameterText = describeModuleParameters(module);
    if (parameterText) root.appendChild(el("div", "detail-inline", parameterText));
  }

  root.appendChild(el("div", "group-label", "监视读数（派生缓存）"));
  if (!domain.readouts.length) {
    root.appendChild(el("div", "muted", "暂无读数。"));
  }
  for (const readout of domain.readouts) {
    const row = el("div", "module");
    row.appendChild(el("span", "", `订单 #${readout.moduleId}`));
    row.appendChild(
      el(
        "span",
        "id",
        readout.feasible
          ? `可行 · 总罐 ${readout.totalJars} · 预计成本 ${readout.plannerCost} · 令牌 ${readout.token}`
          : `不可行${readout.errorCode ? " · " + readout.errorCode : ""} · 令牌 ${readout.token}`
      )
    );
    root.appendChild(row);
    if (readout.skill) {
      root.appendChild(el("div", "order-skill-line", `技能：${describeOrderSkill(readout.skill)}`));
    } else {
      root.appendChild(el("div", "order-skill-line missing", "技能：未绑定（该订单不可执行）"));
    }
  }
  appendOrderStageSummary(root, domain);
  appendProjectedDetails(root, own);
}

function appendSkillSlotSummary(root, own) {
  const allInstances = [
    ...(own.characterSkills ?? []),
    ...(own.currentWeaponSkills ?? []),
    ...(own.reserveWeaponSkills ?? []),
  ];
  const byId = new Map(allInstances.map(instance => [instance.id, instance]));
  const groups = [
    ["角色技能槽", own.characterSkillSlots ?? []],
    ["当前武器技能槽", own.currentWeaponSkillSlots ?? []],
    ["备用武器技能槽", own.reserveWeaponSkillSlots ?? []],
  ];
  root.appendChild(el("div", "group-label", "战斗个体技能槽（当前安装关系）"));
  for (const [label, slots] of groups) {
    const section = el("div", "skill-source-label", label);
    root.appendChild(section);
    if (!slots.length) {
      root.appendChild(el("div", "muted small", "没有配置技能容量槽。"));
      continue;
    }
    for (const slot of slots) {
      const skill = slot.installedSkillId ? byId.get(slot.installedSkillId) : null;
      const row = el("div", "module");
      row.appendChild(el("span", "", slot.id));
      row.appendChild(el("span", "id", skill
        ? `${skill.name} · ${skill.id}`
        : "空槽"));
      root.appendChild(row);
    }
  }
}

function appendSkillInstanceCatalog(root, own) {
  const sections = [
    { label: "角色技能（角色实例授予）", source: "角色技能", items: own.characterSkills ?? [] },
    { label: "当前武器技能（" + (own.currentWeaponId ? weaponName(own.currentWeaponId) : "无当前武器") + "）", source: "当前武器技能", items: own.currentWeaponSkills ?? [] },
    { label: "备用武器技能（" + (own.reserveWeaponId ? weaponName(own.reserveWeaponId) : "无备用武器") + "）", source: "备用武器技能 · 切换后可用", items: own.reserveWeaponSkills ?? [] },
  ];
  root.appendChild(el("div", "group-label", "技能实例与订单槽（真实拥有关系 · 只读）"));
  for (const section of sections) {
    root.appendChild(el("div", "skill-source-label", section.label));
    if (!section.items.length) { root.appendChild(el("div", "muted small", "当前来源没有安装技能实例。")); continue; }
    for (const instance of section.items) {
      const card = el("div", "skill-instance-card");
      card.appendChild(el("div", "skill-instance-title", instance.name));
      card.appendChild(el("div", "skill-instance-meta", section.source + " · " + instance.kind + " · 定义 " + instance.definitionId + " · 实例 " + instance.id));
      const orders = instance.orders ?? [];
      if (!orders.length) card.appendChild(el("div", "skill-plan-empty", "该技能实例的订单槽为空，因此当前不能触发技能效果。"));
      else for (const order of orders) {
        const reqs = (order.requirements ?? []).map((r) => `${prepShapeId(r.shape)}×${r.count}·${liquidLabel(r.liquid)}`).join("，");
        const levelText = order.resolvedLevel > 0
          ? `触发 Lv.${order.resolvedLevel} · ${order.resolvedEffect ? describeOrderSkill(order.resolvedEffect) : ""}`
          : "未达 Lv.1 门槛（不触发技能）";
        card.appendChild(el("div", "skill-plan-row", `订单 ${order.id}${order.enabled === false ? "（已停用）" : ""} · 需求 ${reqs} · 合计 ${order.totalJars} Jar · ${levelText}`));
      }
      root.appendChild(card);
    }
  }
}

function findSkillOrderInstance(view, instanceId, orderId) {
  for (const own of view?.ownUnits ?? []) {
    for (const instances of [own.characterSkills ?? [], own.currentWeaponSkills ?? [], own.reserveWeaponSkills ?? []]) {
      const instance = instances.find((item) => item.id === instanceId);
      const order = instance?.orders?.find((item) => item.id === orderId);
      if (order) return { instance, order };
    }
  }
  return null;
}
function appendOrderStageSummary(root, domain) {
  const executions = domain.world?.executions ?? [];
  const stageFacts = (domain.stateFacts ?? []).filter((fact) => fact.kind === "OrderStage");
  const transitions = (domain.domainEvents ?? []).filter((event) => event.kind === "OrderStageTransitioned");
  const completed = (domain.domainEvents ?? []).filter((event) => event.kind === "OrderMacroCompleted");
  if (!executions.length && !stageFacts.length && !transitions.length && !completed.length) return;

  root.appendChild(el("div", "group-label", "订单执行阶段（后端回传 → 内核事实/事件）"));

  for (const execution of executions) {
    const stateLabel = EXECUTION_STATE_LABELS[execution.state] ?? `状态 #${execution.state}`;
    const card = el("div", "exec-card");
    card.appendChild(
      el(
        "div",
        "exec-title",
        `执行 ${execution.handle}${execution.executionId != null ? ` → 订单 #${execution.executionId}` : ""} · ${stateLabel}`
      )
    );
    const ratio = execution.totalJars > 0 ? Math.max(0, Math.min(1, execution.deliveredJars / execution.totalJars)) : 0;
    const bar = el("div", "exec-bar");
    const fill = el("div", "exec-fill" + (execution.state === 6 ? " done" : ""));
    fill.style.width = `${Math.round(ratio * 100)}%`;
    bar.appendChild(fill);
    card.appendChild(bar);
    card.appendChild(
      el(
        "div",
        "exec-meta",
        `阶段 ${execution.stageIndex + 1} ${orderStageLabel(execution.stageName)}${execution.stageOk ? "（通过）" : "（未通过）"} · 交付 ${execution.deliveredJars}/${execution.totalJars} · 步数 ${execution.stepCount} · 宏内事件 ${execution.eventCount} · 实际消耗 ${execution.actualCost}`
      )
    );
    root.appendChild(card);
  }

  for (const fact of stageFacts) {
    const orderId = fact.subject.split("/order/").pop() ?? fact.subject;
    const stage = el("div", "stage-fact");
    stage.appendChild(el("b", "", `最新阶段事实 · 订单 #${orderId}`));
    stage.appendChild(
      el(
        "span",
        "",
        ` ${orderStageLabel(fact.stage)} · 阶段 ${(fact.stageIndex ?? 0) + 1} ${fact.stageName ?? "-"}${fact.stageOk ? "（通过）" : "（未通过）"} · 调度步 ${fact.schedulerTick ?? "-"}${fact.causeSequence != null ? ` · 起因流事件 #${fact.causeSequence}` : ""}`
      )
    );
    root.appendChild(stage);
  }

  if (transitions.length) {
    root.appendChild(el("div", "loadout-sub", `阶段迁移时间线（最近 ${Math.min(8, transitions.length)} / ${transitions.length} 条域事件）`));
    const timeline = el("ol", "stage-timeline");
    for (const event of transitions.slice(-8)) {
      const cause = event.causeSequence != null ? ` · 起因流事件 #${event.causeSequence}` : "";
      timeline.appendChild(
        el(
          "li",
          "",
          `模块 #${event.moduleId ?? "?"} → ${orderStageLabel(event.state)} · 阶段 ${(event.stageIndex ?? 0) + 1} ${event.stageName ?? "-"}${event.stageOk ? "（通过）" : "（未通过）"} · 调度步 ${event.schedulerTick ?? "-"} · 交付 ${event.deliveredJars ?? 0}/${event.totalJars ?? 0}${cause}`
        )
      );
    }
    root.appendChild(timeline);
  }

  if (completed.length) {
    const last = completed.at(-1);
    root.appendChild(
      el(
        "div",
        "stage-fact done",
        `订单宏完成 · 模块 #${last.moduleId ?? "?"} · 结果 ${last.detail ?? "?"} · 交付 ${last.deliveredJars ?? 0}/${last.totalJars ?? 0}${last.causeSequence != null ? ` · 起因流事件 #${last.causeSequence}` : ""}`
      )
    );
  }
}

function describeWeapon(weapon) {
  const mode = weapon.targetMode === "Group"
    ? `至多 ${weapon.maxTargets} 个目标`
    : weapon.targetMode === "Random"
      ? `随机 ${weapon.maxTargets} 个目标`
      : "单个目标";
  return `${weapon.id} · 类别 ${weapon.categoryId} · 伤害 ${weapon.damagePerHit}×${weapon.hitCount} · 射速修正 ${weapon.tickModifier} · 射程 ${weapon.range} · ${mode}`;
}

function describeModuleParameters(module) {
  if (module.producer) {
    const p = module.producer;
    const product = p.outputKind === 1 || p.outputKind === 2 ? `${producerOutputLabel(p.outputKind)} ${p.shape ?? "-"}` : producerOutputLabel(p.outputKind);
    return `周期 ${p.intervalTicks} tick · 每周期产量 ${p.amountPerCycle} · 缓冲 ${p.buffered}/${p.bufferCapacity} · 已累计 ${p.elapsedTicks} tick · ${product} · 液性 ${liquidLabel(p.liquid)}`;
  }
  if (module.workbench) {
    const w = module.workbench;
    return `占槽 ${w.slot === 0 ? "主" : "副"} · 罐容量 ${w.jarCapacity} · 液容量 ${capacityLabel(w.liquidCapacity)} · 储液 ${liquidLabel(w.storedLiquidType)} ${w.storedLiquidCount} · 主形状 [${w.mainShapes.join(",")}] · 额外形状 [${w.extraShapes.join(",")}] · 可接受液 [${w.acceptedLiquids.map(liquidLabel).join(",")}] · 后端句柄 ${w.backendHandle ?? "-"}`;
  }
  if (module.order) {
    const o = module.order;
    const requirements = o.requirements.map((r) => `${r.shape}×${r.count}`).join("、");
    return `订单类型 ${o.type === 0 ? "A" : "B"} · 需求 ${requirements}`;
  }
  return "";
}

function appendProjectedDetails(root, own) {
  if (own?.currentWeapon) root.appendChild(el("div", "order-skill-line", `当前武器参数：${describeWeapon(own.currentWeapon)}`));
  if (own?.reserveWeapon) root.appendChild(el("div", "order-skill-line", `备用武器参数：${describeWeapon(own.reserveWeapon)}`));
  appendOntologyDetails(root, own);
  appendResourceWorldDetails(root, own);
}

const STATE_FACT_KINDS = { Exists: "存在", Frozen: "冻结", Dead: "死亡", Lost: "来源丢失", OrderStage: "订单阶段" };
const REGISTRY_RECORD_KINDS = { Entity: "实体", ActionSlot: "行动槽", AbilitySource: "能力来源", OrderExecution: "订单实例" };
const DOMAIN_EVENT_KINDS = {
  ProducerProduced: "生产者产出",
  ResourceDelivered: "资源交付",
  ProducerDeliveryBlocked: "交付受阻",
  OrderMonitorRefreshed: "订单读数刷新",
  OrderStageTransitioned: "订单阶段迁移",
  OrderMacroCompleted: "订单宏完成",
  AssemblyChanged: "装配变更",
  DomainFrozen: "域冻结",
  ResourceTransferred: "资源转移",
};
const ABILITY_SOURCE_KINDS = { WeaponSkill: "武器技能", OrderSkill: "订单技能" };
const STATE_FACT_VISIBILITIES = { OwnerPrivate: "仅拥有者", Public: "公开" };

function appendOntologyDetails(root, own) {
  const facts = own?.domain?.stateFacts ?? [];
  const slots = own?.domain?.registeredSlots ?? [];
  const domainEvents = own?.domain?.domainEvents ?? [];
  if (!facts.length && !slots.length && !domainEvents.length) return;
  const details = el("details", "detail-disclosure");
  details.appendChild(
    el("summary", "", `状态事实与来源登记（仅自己可见）· ${facts.length} 条事实 · ${slots.length} 个主体 · ${domainEvents.length} 条域事件`)
  );
  const body = el("div", "detail-body");
  for (const fact of facts) {
    const kind = STATE_FACT_KINDS[fact.kind] ?? fact.kind;
    const visibility = STATE_FACT_VISIBILITIES[fact.visibility] ?? fact.visibility;
    const stageDetail = fact.kind === "OrderStage"
      ? ` · 阶段状态 ${orderStageLabel(fact.stage)} · 阶段 ${(fact.stageIndex ?? 0) + 1} ${fact.stageName ?? "-"}${fact.stageOk ? "（通过）" : "（未通过）"} · 调度步 ${fact.schedulerTick ?? "-"}`
      : "";
    body.appendChild(
      el(
        "div",
        "detail-line small",
        `事实 ${fact.subject} · ${kind} = ${fact.value ? "真" : "假"}${stageDetail} · 来源 ${fact.source} · 原因 ${fact.reason}${fact.causeSequence != null ? ` · 起因流事件 #${fact.causeSequence}` : ""} · rev ${fact.revision} · tick ${fact.tick} · ${visibility}`
      )
    );
  }
  for (const slot of slots) {
    const kind = REGISTRY_RECORD_KINDS[slot.kind] ?? slot.kind;
    const visibility = STATE_FACT_VISIBILITIES[slot.visibility] ?? slot.visibility;
    const specific = slot.kind === "ActionSlot"
      ? ` · 槽 ${slot.actionSlot}`
      : slot.kind === "AbilitySource"
        ? ` · 来源类型 ${ABILITY_SOURCE_KINDS[slot.sourceKind] ?? slot.sourceKind}${slot.weaponOrdinal != null ? ` · 武器序号 ${slot.weaponOrdinal}` : ""}${slot.orderId != null ? ` · 订单 #${slot.orderId}` : ""}`
        : slot.kind === "OrderExecution"
          ? ` · 订单实例 #${slot.orderId ?? "-"}`
          : "";
    body.appendChild(
      el(
        "div",
        "detail-line small",
        `登记 ${slot.subject} · ${kind} · 拥有者 ${slot.ownerSubject} · 注册者 ${slot.sourceId} · tick ${slot.tick} · ${visibility}${specific}`
      )
    );
  }
  for (const domainEvent of domainEvents.slice(-60)) {
    const kind = DOMAIN_EVENT_KINDS[domainEvent.kind] ?? domainEvent.kind;
    const extra = [];
    if (domainEvent.moduleId != null) extra.push(`模块 #${domainEvent.moduleId}`);
    if (domainEvent.kind === "ResourceTransferred") {
      const direction = domainEvent.transferDirection === "Incoming" ? "转入自" : "转出至";
      if (domainEvent.counterpartDomainId != null) extra.push(`${direction} 域 #${domainEvent.counterpartDomainId}`);
      if (domainEvent.amount != null) extra.push(`跨界罐数 ${domainEvent.amount}`);
    } else if (domainEvent.amount != null) extra.push(`数量 ${domainEvent.amount}`);
    if (domainEvent.buffered != null) extra.push(`缓冲 ${domainEvent.buffered}`);
    if (domainEvent.shape) extra.push(`形状 ${domainEvent.shape}`);
    if (domainEvent.liquid != null) extra.push(`液性 ${liquidLabel(domainEvent.liquid)}`);
    if (domainEvent.state) extra.push(`阶段状态 ${orderStageLabel(domainEvent.state)}`);
    if (domainEvent.stageName != null) extra.push(`阶段 ${(domainEvent.stageIndex ?? 0) + 1} ${domainEvent.stageName}${domainEvent.stageOk ? "（通过）" : "（未通过）"}`);
    if (domainEvent.schedulerTick != null) extra.push(`调度步 ${domainEvent.schedulerTick}`);
    if (domainEvent.deliveredJars != null && domainEvent.totalJars != null) extra.push(`交付 ${domainEvent.deliveredJars}/${domainEvent.totalJars}`);
    if (domainEvent.feasible != null) extra.push(domainEvent.feasible ? "可执行" : `不可执行${domainEvent.errorCode ? " " + domainEvent.errorCode : ""}`);
    if (domainEvent.assemblyVersion != null) extra.push(`装配版本 ${domainEvent.assemblyVersion}`);
    if (domainEvent.detail) extra.push(domainEvent.kind === "ResourceDelivered" ? producerOutputLabel(domainEvent.detail) : domainEvent.detail);
    body.appendChild(
      el(
        "div",
        "detail-line small",
        `域事件 #${domainEvent.sequence} · ${kind}${extra.length ? " · " + extra.join(" · ") : ""}${domainEvent.causeSequence != null ? ` · 起因流事件 #${domainEvent.causeSequence}` : ""}`
      )
    );
  }
  details.appendChild(body);
  root.appendChild(details);
}

const RESOURCE_ZONE_LABELS = ["资源区", "主工作台", "副工作台", "订单区"];
const RESOURCE_SHAPE_VISUALS = {
  "木": { symbol: "◆", color: "#22c55e" },
  "火": { symbol: "▲", color: "#ef4444" },
  "土": { symbol: "■", color: "#d97706" },
  "金": { symbol: "✦", color: "#eab308" },
  "水": { symbol: "●", color: "#3b82f6" },
};
const RESOURCE_SHAPE_VISUALS_BY_ID = {
  wood: { symbol: "◆", color: "#22c55e" },
  fire: { symbol: "▲", color: "#ef4444" },
  earth: { symbol: "■", color: "#d97706" },
  metal: { symbol: "✦", color: "#eab308" },
  water: { symbol: "●", color: "#3b82f6" },
};

function resourceZoneLabel(zone) {
  return RESOURCE_ZONE_LABELS[zone] ?? `区 #${zone}`;
}

function resourceShapeMeta(shape) {
  const text = String(shape ?? "");
  return RESOURCE_SHAPE_VISUALS[text]
    ?? RESOURCE_SHAPE_VISUALS_BY_ID[text]
    ?? { symbol: "◇", color: "#7dd3fc" };
}

function resourceLiquidClass(liquid) {
  return liquid === 1 ? "liquid-yin" : liquid === 2 ? "liquid-yang" : "liquid-empty";
}

// Renders the owner-private four-zone flow board: each Jar is an identity card
// (shape symbol/color + liquid badge + short JarId + lock state) and loose liquid is typed stock.
function appendResourceFlowBoard(root, world) {
  const board = el("div", "resource-flow-board");
  const zones = world.zones ?? [];
  const order = [0, 1, 2, 3];
  const ordered = order.map((id) => zones.find((zone) => zone.zone === id)).filter(Boolean);
  for (const zone of zones) {
    if (!ordered.includes(zone)) ordered.push(zone);
  }

  for (const zone of ordered) {
    const card = el("section", `flow-zone zone-${zone.zone}`);
    const workbench = zone.workbenchId
      ? `<div class="flow-workbench"><span>工作台</span><code title="${htmlEscape(zone.workbenchId)}">${htmlEscape(String(zone.workbenchId).slice(0, 12))}</code></div>`
      : "";
    const jars = zone.jars ?? [];
    const jarHtml = jars.length
      ? jars.map((jar) => {
          const meta = resourceShapeMeta(jar.shape);
          const fullId = String(jar.id ?? "");
          const shortId = fullId.length > 12 ? `${fullId.slice(0, 12)}…` : fullId;
          const liquidClass = resourceLiquidClass(jar.liquid);
          const lock = jar.isLocked
            ? `<em>已锁${jar.lockedExecutionId != null ? ` → 执行 #${jar.lockedExecutionId}` : ""}</em>`
            : "";
          return `<div class="flow-jar ${liquidClass}${jar.isLocked ? " is-locked" : ""}" title="形状 ${htmlEscape(jar.shape)} · 液性 ${htmlEscape(liquidLabel(jar.liquid))} · 完整 JarId：${htmlEscape(fullId)}">
            <b><span class="shape-glyph" style="color:${meta.color}">${htmlEscape(meta.symbol)}</span>${htmlEscape(jar.shape || "未知形状")}</b>
            <span class="liquid-badge ${liquidClass}">${htmlEscape(liquidLabel(jar.liquid))}</span>
            <code>Jar ${htmlEscape(shortId)}</code>
            ${lock}
          </div>`;
        }).join("")
      : `<div class="empty-inline">当前区域没有罐</div>`;

    const stocks = (zone.liquidStocks ?? []).filter((stock) => stock.count > 0 || stock.reservedCount > 0 || stock.availableCount > 0);
    let liquidHtml;
    if (stocks.length) {
      liquidHtml = stocks.map((stock) => `<div class="flow-liquid-row">
        <span>${htmlEscape(liquidLabel(stock.liquid))}</span>
        <b>${stock.count}</b>
        <small>可用 ${stock.availableCount} · 预留 ${stock.reservedCount}</small>
      </div>`).join("");
    } else if (zone.storedLiquidCount > 0) {
      liquidHtml = `<div class="flow-liquid-row">
        <span>${htmlEscape(liquidLabel(zone.storedLiquidType))}</span>
        <b>${zone.storedLiquidCount}</b>
        <small>可用 ${zone.availableLiquidCount} · 预留 ${zone.reservedLiquidCount}</small>
      </div>`;
    } else {
      liquidHtml = `<div class="empty-inline">无散装液库存</div>`;
    }

    const liquidTotal = stocks.length
      ? stocks.reduce((sum, stock) => sum + stock.count, 0)
      : zone.storedLiquidCount;
    const jarCapacity = capacityLabel(zone.jarCapacity);
    const liquidCapacity = capacityLabel(zone.liquidCapacity);
    card.innerHTML = `
      <div class="flow-zone-head">
        <div><span class="zone-kicker">ZONE ${zone.zone + 1} / 4</span><h3>${htmlEscape(resourceZoneLabel(zone.zone))}</h3></div>
        <span class="zone-count">${jars.length} 罐</span>
      </div>
      ${workbench}
      <div class="flow-resource-title">罐实例（形状 · 液性 · JarId）</div>
      <div class="flow-jars">${jarHtml}</div>
      <div class="flow-resource-title">散装液库存</div>
      <div class="flow-liquids">${liquidHtml}</div>
      <div class="flow-capacity">占用 ${jars.length}/${jarCapacity} 罐 · 散装液 ${liquidTotal}/${liquidCapacity}</div>`;
    board.appendChild(card);
  }

  if (!ordered.length) {
    board.appendChild(el("div", "empty-inline", "该域尚未暴露资源世界快照。"));
  }
  root.appendChild(board);
}

function appendResourceWorldDetails(root, own) {
  const world = own?.domain?.world;
  if (!world) return;
  const details = el("details", "detail-disclosure");
  const jarCount = world.zones.reduce((sum, zone) => sum + zone.jars.length, 0);
  const pendingExecutions = world.executions.filter((execution) => execution.state >= 0 && execution.state <= 5).length;
  details.appendChild(
    el("summary", "", `完整资源世界明细（仅自己可见）· ${world.zones.length} 区 · ${jarCount} 罐 · ${world.workbenches.length} 工作台 · ${world.executions.length} 执行（${pendingExecutions} 未终局）`)
  );
  const body = el("div", "detail-body");
  for (const zone of world.zones) {
    body.appendChild(
      el(
        "div",
        "detail-line",
        `区 #${zone.zone} v${zone.version} · 罐 ${zone.jars.length}/${capacityLabel(zone.jarCapacity)} · 液容量 ${capacityLabel(zone.liquidCapacity)} · 存量 ${liquidLabel(zone.storedLiquidType)} ${zone.storedLiquidCount}（预留 ${zone.reservedLiquidCount} / 可用 ${zone.availableLiquidCount}）· 工作台 ${zone.workbenchId ?? "无"} · 槽代 ${zone.slotGeneration} · 可接受液 [${zone.acceptedLiquids.map(liquidLabel).join(",")}]`
      )
    );
    for (const jar of zone.jars) {
      body.appendChild(
        el(
          "div",
          "detail-line small",
          `罐 ${jar.id} · ${jar.shape} / ${liquidLabel(jar.liquid)} · 区 #${jar.zone} · ${jar.isLocked ? `已锁${jar.lockedExecutionId != null ? " → 执行 #" + jar.lockedExecutionId : ""}` : "未锁"}`
        )
      );
    }
    for (const stock of zone.liquidStocks) {
      body.appendChild(el("div", "detail-line small", `散装液分账 ${liquidLabel(stock.liquid)} · 存量 ${stock.count} · 已预留 ${stock.reservedCount} · 可用 ${stock.availableCount}`));
    }
    for (const reservation of zone.reservations) {
      body.appendChild(el("div", "detail-line small", `液体预留 → 执行 #${reservation.executionId} · ${reservation.count}`));
    }
  }
  for (const workbench of world.workbenches) {
    body.appendChild(
      el(
        "div",
        "detail-line",
        `工作台 ${workbench.handle} · ${workbench.id} · 代 ${workbench.generation} · 罐 ${workbench.jarCount}/${capacityLabel(workbench.jarCapacity)} · 液容量 ${capacityLabel(workbench.liquidCapacity)} · 储液 ${liquidLabel(workbench.storedLiquidType)} ${workbench.storedLiquidCount}（预留 ${workbench.reservedLiquidCount} / 可用 ${workbench.availableLiquidCount}）· 队列 ${workbench.queueCount} · 待取结果 ${workbench.pendingResultCount}`
      )
    );
    for (const item of workbench.queue) {
      body.appendChild(el("div", "detail-line small", `队列 → 执行 #${item.executionId} · ${item.operation} · ${item.jarShape}/${liquidLabel(item.jarLiquid)}`));
    }
  }
  for (const execution of world.executions) {
    body.appendChild(
      el(
        "div",
        "detail-line",
        `执行 ${execution.handle}${execution.executionId != null ? " → 订单 #" + execution.executionId : ""} · ${EXECUTION_STATE_LABELS[execution.state] ?? "状态#" + execution.state} · 阶段 ${execution.stageIndex + 1} ${orderStageLabel(execution.stageName)}${execution.stageOk ? "（通过）" : "（未通过）"} · 交付 ${execution.deliveredJars}/${execution.totalJars} · 步数 ${execution.stepCount} · 宏内事件 ${execution.eventCount} · 实际消耗 ${execution.actualCost}`
      )
    );
  }
  details.appendChild(body);
  root.appendChild(details);
}

function describeOrderSkill(skill) {
  if (!skill) return "未绑定技能";
  const effect = skill.effect === "Heal" ? `治疗 ${skill.value}` : `伤害 ${skill.value}`;
  const side = skill.targetSide === "Ally" ? "友方" : "敌方";
  const mode = skill.targetMode === "Group"
    ? `至多 ${skill.maxTargets} 个目标`
    : skill.targetMode === "Random"
      ? `随机 ${skill.maxTargets} 个目标`
      : "单个目标";
  const self = skill.targetSide === "Ally" && skill.allowSelf ? " · 可含自己" : "";
  return `${skill.name}：${effect} · ${side} · ${mode} · 射程 ${skill.range}${self}`;
}

function legalOrderTargets(view, own, skill) {
  const ownBattleUnit = view.battle.units.find((unit) => unit.unitId === own?.unitId);
  if (!ownBattleUnit || !skill) return [];
  return view.battle.units.filter((unit) => {
    if (unit.dead) return false;
    if (Math.abs(unit.cell - ownBattleUnit.cell) > skill.range) return false;
    const isAlly = unit.side === ownBattleUnit.side;
    if (skill.targetSide === "Ally") {
      return isAlly && (skill.allowSelf || unit.unitId !== ownBattleUnit.unitId);
    }
    return !isAlly;
  });
}

function renderActions() {
  const root = $("actions");
  root.replaceChildren();
  const view = state.view;
  if (view.status === "Paused") {
    root.appendChild(el("div", "empty-note", "会话处于历史暂停状态：本页面不提供时间控制入口，请开始新对局或查看只读回放。"));
    return;
  }
  if (view.status === "Faulted") {
    root.appendChild(el("div", "empty-note", "会话已故障隔离，不能恢复或继续提交。可查看/导出只读回放，或点击右上角「新对局」。"));
    return;
  }
  if (view.status !== "Active") {
    root.appendChild(el("div", "empty-note", view.status === "Completed" ? "对局已结束，可点击右上角「新对局」。" : "等待会话进入可行动状态。"));
    return;
  }

  const battle = view.battle;
  if (state.hotSeat && state.pendingSeat && state.activeSeat !== state.pendingSeat) {
    root.appendChild(
      el("div", "empty-note", `轮到${seatDisplayName(state.pendingSeat)}行动，请把设备交给对方后由该玩家接手。`)
    );
    const handoffGroup = el("div", "group");
    handoffGroup.appendChild(
      button(`我是${seatDisplayName(state.pendingSeat)}，接手行动`, handoffSeat)
    );
    root.appendChild(handoffGroup);
    return;
  }

  if (!state.awaitingHuman) {
    const note = state.hotSeat
      ? "当前没有待行动单位：点击下方按钮显式推进一个世界 tick，不会自动跑时；读条完成后由待行动席位接手。"
      : "手动时间：当前没有轮到你行动。点击下方「继续」只会显式推进一个世界 tick，不会自动跑时；读条完成后请等待手动操作。";
    root.appendChild(el("div", "empty-note", note));
    const group = el("div", "group");
    group.appendChild(button("继续：单步推进 1 tick（AdvanceTick）", () => submitIntent({ kind: "AdvanceTick" }), "secondary"));
    root.appendChild(group);
    return;
  }

  root.appendChild(
    el(
      "div",
      "draft-help",
      state.draft
        ? "正在编辑私有草稿：下面的行动只追加到草稿，不会写入公开战场或事件流。"
        : "点选行动会先建立一份私有草稿；你可以回退、续编，确认后才会公开。"
    )
  );
  const clock = el("div", "group time-controls");
  clock.appendChild(el("span", "muted", "手动时间：现在轮到你行动；请从下方选择行动。生产与读条只随显式单步前进，不会自动跑时。"));
  root.appendChild(clock);

  const branchView = state.draft?.view ?? view;
  const enemies = branchView.battle.units.filter((u) => u.side !== currentOwnSide() && !u.dead);
  const own = state.draft ? draftOwnUnit(branchView) : ownUnit(branchView);
  const ownDomain = own?.domain;
  const orderModules = new Set(
    (ownDomain?.modules ?? [])
      .filter((m) => m.kind === "Order" && m.installed && m.enabled)
      .map((m) => m.moduleId)
  );
  const feasibleOrders = (ownDomain?.readouts ?? []).filter((r) => r.feasible && orderModules.has(r.moduleId));

  root.appendChild(el("div", "group-label", "攻击（加入草稿：combat.attack）"));
  const attackGroup = el("div", "group");
  const attackCandidates = (state.availableActions ?? []).filter((c) => c.actionId === "combat.attack");
  if (!attackCandidates.length) {
    attackGroup.appendChild(el("span", "muted", "当前没有合法的武器攻击（已按权威候选过滤射程、目标与行动锁定）。"));
  }
  for (const candidate of attackCandidates) {
    if (candidate.targetUnitId == null) {
      attackGroup.appendChild(
        button("施放武器攻击（群体 / 随机，无需指定目标）", () => appendDraftStep({ actionId: "combat.attack" }))
      );
      continue;
    }
    const enemy = branchView.battle.units.find((u) => u.unitId === candidate.targetUnitId);
    if (!enemy) continue;
    attackGroup.appendChild(
      button(`攻击 ${unitName(enemy.unitId)}（HP ${enemy.hp}/${enemy.maxHp}）`, () => {
        appendDraftStep({ actionId: "combat.attack", targetUnitId: enemy.unitId });
      })
    );
  }
  root.appendChild(attackGroup);

  root.appendChild(el("div", "group-label", "技能实例（订单槽 + 资源交付：combat.use_skill）"));
  const skillGroup = el("div", "group");
  const skillCandidates = (state.availableActions ?? []).filter((c) => c.actionId === "combat.use_skill");
  if (!skillCandidates.length) {
    skillGroup.appendChild(el("span", "muted", "当前没有可用技能实例，或没有满足资源条件且达到 Lv.1 门槛的订单实例。备用武器技能不会显示。"));
  }
  const skillsByEntry = new Map();
  for (const candidate of skillCandidates) {
    const key = `${candidate.skillInstanceId ?? "unknown"}:${candidate.skillOrderInstanceId ?? "unknown"}`;
    if (!skillsByEntry.has(key)) skillsByEntry.set(key, []);
    skillsByEntry.get(key).push(candidate);
  }
  for (const [key, candidates] of skillsByEntry) {
    const first = candidates[0];
    const skill = first.skill;
    const card = el("div", "order-card skill-card");
    card.appendChild(el("div", "order-title", `技能实例 · ${skill?.name ?? "未命名"}`));
    card.appendChild(el("div", "order-skill-line", describeOrderSkill(skill)));
    card.appendChild(el("div", "muted small", `实例 ${first.skillInstanceId} · 订单 ${first.skillOrderInstanceId}${skill?.level ? ` · 触发 Lv.${skill.level}` : ""}`));
    const appendCandidate = (candidate) => appendDraftStep({
      actionId: "combat.use_skill",
      targetUnitId: candidate.targetUnitId ?? null,
      skillInstanceId: candidate.skillInstanceId,
      skillOrderInstanceId: candidate.skillOrderInstanceId,
      optionId: candidate.optionId,
      optionVersion: candidate.optionVersion,
    });
    const targetless = candidates.find((c) => c.targetUnitId == null);
    if (targetless) {
      card.appendChild(el("div", "muted", "该方案由规则自动选择目标，无需指定单位。"));
      card.appendChild(button(`使用技能：${skill?.name ?? "技能"}${skill?.level ? ` Lv.${skill.level}` : ""}`, () => appendCandidate(targetless), "skill"));
    } else {
      const ids = candidates.map((c) => c.targetUnitId).filter((id) => id != null);
      if (!ids.includes(Number(skillTargets[key]))) skillTargets[key] = ids[0];
      const select = el("select", "order-target skill-target");
      for (const id of ids) {
        const target = branchView.battle.units.find((u) => u.unitId === id);
        if (!target) continue;
        const option = el("option", "", `单位 #${target.unitId} · ${target.roleName ?? "角色"}（HP ${target.hp}/${target.maxHp}）`);
        option.value = String(target.unitId);
        option.selected = Number(skillTargets[key]) === target.unitId;
        select.appendChild(option);
      }
      select.addEventListener("change", () => { skillTargets[key] = Number(select.value); });
      card.appendChild(select);
      card.appendChild(button(`使用技能方案：${skill?.name ?? "技能"}`, () => {
        const selected = candidates.find((c) => c.targetUnitId === Number(skillTargets[key]));
        if (selected) appendCandidate(selected);
      }, "skill"));
    }
    skillGroup.appendChild(card);
  }
  root.appendChild(skillGroup);



  root.appendChild(el("div", "group-label", "整备与其他"));
  const misc = el("div", "group");
  const swapCandidates = (state.availableActions ?? []).filter((c) => c.actionId === "prep.swap" && c.targetPositionId);
  for (const candidate of swapCandidates) {
    const label = candidate.targetUnitId == null
      ? `移动到空位 ${candidate.targetPositionId}`
      : `与 ${unitName(candidate.targetUnitId)}（单位 ${candidate.targetUnitId}）交换位置`;
    misc.appendChild(button(label + "（加入草稿）", () => {
      appendDraftStep({ actionId: "prep.swap", targetUnitId: candidate.targetUnitId ?? null, targetPositionId: candidate.targetPositionId });
    }, "secondary"));
  }
  const switchCandidate = (state.availableActions ?? []).find((c) => c.actionId === "prep.switch");
  if (switchCandidate && own?.reserveWeaponId) {
    misc.appendChild(
      button(`切换备用武器（${own.reserveWeaponId}，加入草稿）`, () => appendDraftStep({ actionId: "prep.switch" }), "secondary")
    );
  }
  const skip = button("空计划（直接公开跳过本次行动）", () => submitPlan([]), "ghost");
  if (state.draft) {
    skip.disabled = true;
    skip.title = "当前有未确认草稿；请先确认或取消草稿。";
  }
  misc.appendChild(skip);
  root.appendChild(misc);
}

function stepDescription(step) {
  if (step.actionId === "combat.attack") {
    if (step.targetUnitId == null) return "施放武器攻击（群体 / 随机，无需指定目标）";
    const name = unitName(step.targetUnitId);
    return `攻击 ${name}（目标单位 ${step.targetUnitId}）`;
  }
  if (step.actionId === "combat.use_skill") {
    const targetText = step.targetUnitId == null ? "（自动目标）" : ` → ${unitName(step.targetUnitId)}（单位 ${step.targetUnitId}）`;
    return `使用技能实例 ${step.skillInstanceId} · 订单 ${step.skillOrderInstanceId}${targetText}`;
  }
  if (step.actionId === "prep.switch") return "切换备用武器";
  if (step.actionId === "prep.swap") {
    return step.targetUnitId != null
      ? `与 ${unitName(step.targetUnitId)}（单位 ${step.targetUnitId}）交换位置`
      : `移动到空位 ${step.targetPositionId}`;
  }
  return String(step.actionId ?? "未知步骤");
}

const LOCK_SLOT_LABELS = { Prep: "整备锁", Combat: "交战锁" };

function previewEffectDescription(effect) {
  const unit = effect.unitId != null ? unitName(effect.unitId) : "—";
  const other = effect.otherUnitId != null ? unitName(effect.otherUnitId) : "—";
  switch (effect.kind) {
    case "Damage":
      return `对 ${unit} 造成 ${effect.value} 点伤害`;
    case "Heal":
      return `为 ${unit} 恢复 ${effect.value} 点生命`;
    case "Swap":
      return `交换 ${unit} 与 ${other} 的位置`;
    case "Move":
      return `${unit} 移动到空位（格位 ${effect.value ?? "?"}）`;
    case "SwitchWeapon":
      return `${unit} 切换武器（速度修正 ${effect.value ?? 0}）`;
    case "WeaponConsumed":
      return `${unit} 当前武器耗尽`;
    case "RandomChoice":
      return `随机选择 ${effect.candidateCount ?? "?"} 个候选之一`;
    case "OrderAction":
      return `订单宏：交付 ${effect.value ?? "?"} 件，规划代价 ${effect.candidateCount ?? "?"}`;
    default:
      return String(effect.kind);
  }
}

function renderDraft() {
  const card = $("draftCard");
  const root = $("draft");
  const draft = state.draft;
  if (!draft) {
    card.classList.add("hidden");
    root.replaceChildren();
    return;
  }

  card.classList.remove("hidden");
  root.replaceChildren();
  root.appendChild(
    el("div", "draft-help", "这是待确认的行动分支：可回退、替换或续编。下面的变化仅你可见，公开战场与事件流在确认前保持不变。")
  );

  const summary = el("div", "draft-summary");
  const addSummary = (label, value) => {
    const item = el("div", "draft-summary-item");
    item.appendChild(el("span", "muted", label));
    item.appendChild(el("b", "", value));
    summary.appendChild(item);
  };
  addSummary("草稿编号", draft.draftId);
  addSummary("公开基线修订", draft.baseRevision);
  addSummary("当前深度", `${draft.depth} 步`);
  const previewStepsForSummary = state.planPreview?.steps ?? [];
  const lockOrder = [];
  for (const item of previewStepsForSummary) {
    if (item.lockSlot && !lockOrder.includes(item.lockSlot)) lockOrder.push(item.lockSlot);
  }
  addSummary("使用锁顺序", lockOrder.length
    ? lockOrder.map((slot) => LOCK_SLOT_LABELS[slot] ?? slot).join(" → ")
    : "—");
  root.appendChild(summary);

  root.appendChild(el("div", "group-label", "已编排步骤（按执行顺序）"));
  const steps = draft.steps ?? [];
  const previewSteps = state.planPreview?.steps ?? [];
  if (!steps.length) {
    root.appendChild(el("div", "muted", "空草稿：追加一个行动步骤后才可以确认，或直接取消。"));
  }
  steps.forEach((step, index) => {
    const row = el("div", "draft-step");
    const text = el("div", "draft-step-text");
    const previewStep = previewSteps.find((item) => item.stepIndex === index);
    const lock = previewStep?.lockSlot ? ` · ${LOCK_SLOT_LABELS[previewStep.lockSlot] ?? previewStep.lockSlot}` : "";
    text.appendChild(el("b", "", `第 ${index + 1} 步${lock}`));
    text.appendChild(el("span", "", stepDescription(step)));
    if (previewStep?.reject) {
      text.appendChild(el("span", "draft-preview-reject", `预计拒绝：${previewStep.reject.code}`));
    } else if (previewStep?.effects?.length) {
      text.appendChild(
        el("span", "muted", `预计：${previewStep.effects.map(previewEffectDescription).join("；")}`)
      );
    }
    row.appendChild(text);
    row.appendChild(
      button(`回退到此步前（保留 ${index} 步）`, () => rollbackDraft(index), "secondary small")
    );
    root.appendChild(row);
  });

  if (state.planPreview) {
    if (state.planPreview.accepted) {
      const lockText = lockOrder.length
        ? lockOrder.map((slot) => LOCK_SLOT_LABELS[slot] ?? slot).join(" → ")
        : "—";
      root.appendChild(
        el(
          "div",
          "draft-preview-ok",
          `预计校验通过：共 ${steps.length} 步，锁顺序 ${lockText}（试算不改变公开状态与随机数）`
        )
      );
    } else if (state.planPreview.reject) {
      const stepText = state.planPreview.reject.stepIndex >= 0
        ? `（步骤 ${state.planPreview.reject.stepIndex + 1}）`
        : "";
      root.appendChild(
        el("div", "draft-preview-reject", `当前步骤序列预计不可提交：${state.planPreview.reject.code}${stepText}`)
      );
    }
  }

  const controls = el("div", "draft-controls");
  const confirm = button("确认行动并公开", confirmDraft);
  if (!steps.length) {
    confirm.disabled = true;
    confirm.title = "空草稿不能确认；请先追加步骤或取消草稿。";
  }
  controls.appendChild(confirm);
  controls.appendChild(button("取消草稿", cancelDraft, "secondary"));
  root.appendChild(controls);

  if (draft.view) {
    const preview = el("details", "draft-preview");
    preview.open = true;
    preview.appendChild(el("summary", "", "草稿分支内预览（尚未公开）"));
    const publicUnits = new Map(state.view.battle.units.map((u) => [u.unitId, u]));
    const branchUnits = el("div", "draft-units");
    for (const unit of draft.view.battle.units) {
      const before = publicUnits.get(unit.unitId);
      const changed = before && (before.hp !== unit.hp || before.dead !== unit.dead);
      const line = el(
        "div",
        "draft-unit" + (changed ? " changed" : ""),
        `${unit.roleName ?? unitName(unit.unitId)}：HP ${unit.hp}/${unit.maxHp}${
          changed ? `（公开 ${before.hp}/${before.maxHp}）` : ""
        }${unit.dead ? " · 已倒下" : ""}`
      );
      branchUnits.appendChild(line);
    }
    preview.appendChild(branchUnits);
    const branchDomain = el("div", "domain draft-domain");
    appendOwnDomains(branchDomain, draft.view);
    preview.appendChild(branchDomain);
    root.appendChild(preview);
  }
}

function showPrepSurface(seed) {
  $("battleRoot").classList.add("hidden");
  $("prepRoot").classList.remove("hidden");
  setNotice("");
  $("apiVersionPill").textContent = `API ${metaInfo?.apiVersion ?? apiVersion ?? "-"}`;
  $("apiVersionPill").title = metaInfo
    ? `内容 ${metaInfo.content?.contentVersion ?? "-"} · ${metaInfo.content?.contentHash ?? ""}`
    : "";
  $("phasePill").textContent = "阶段 准备";
  $("phasePill").className = "pill accent";
  $("roundPill").textContent = "回合 —";
  $("tickPill").textContent = "Tick —";
  $("revisionPill").textContent = seed == null ? "Rev —" : `种子 ${seed}`;
  const stageSeat = state?.preparation?.view?.actingSeat ?? (handoff ? "Player1" : "Player0");
  $("viewerPill").textContent = `视角 ${sideLabel(stageSeat)} · 编成`;
  updateMetaDisplay();
}

function seatDisplayName(seat) {
  if (seat === "Player0") return "玩家一（P0）";
  if (seat === "Player1") return "玩家二（P1）";
  return String(seat);
}

function showNoticeForCurrentSurface(message, ok = false) {
  if (state && !state.preparation) {
    setNotice(message, ok);
    return;
  }
  prepNotice = message || "";
  if (state || handoff) render();
  else renderHandoff();
}

function prepRejectText(result) {
  if (result.reject && result.reject !== "None") {
    const label = PREP_REJECT_LABELS[result.reject] ?? String(result.reject);
    return `${label}（${result.reject}）`;
  }
  if (result.ack && !result.ack.accepted) {
    return rejectDescription(result.ack.reject, result.ack.actionReject);
  }
  return "未接受（没有提供原因）";
}

async function submitPreparation(payload) {
  if (busy) return null;
  busy = true;
  let result;
  try {
    result = await requestJson(API.preparation, payload);
  } catch (error) {
    prepNotice = "准备请求失败：" + error.message;
    busy = false;
    render();
    return null;
  }
  busy = false;
  const nextView = result.state?.preparation?.view ?? null;
  if (!result.accepted) {
    prepNotice = `准备操作被拒绝：${prepRejectText(result)}`;
    render();
    return result;
  }
  if (payload.operation === "Lock" && nextView?.stage === "PreparingPlayer1") {
    lastSeed = result.state.seed;
    handoff = { seat: "Player1", seed: result.state.seed };
    state = null;
    prepEditing = {};
    formationEditing = {};
    prepActiveTab = "roster";
    orderTargets = {};
    skillTargets = {};
    prepNotice = "";
    render();
    return result;
  }

  state = result.state;
  if (payload.operation === "BeginBattle") battleActiveTab = "battle";
  lastSeed = state.seed ?? lastSeed;
  if (payload.operation !== "ConfigureSkillOrders") prepEditing = {};
  formationEditing = {};
  orderTargets = {};
  skillTargets = {};
  prepNotice = "";
  render();
  if (result.ack && !result.ack.accepted) {
    setNotice(`开始战斗被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}`);
  }
  return result;
}

async function resumeForPlayer1() {
  if (busy || !handoff) return;
  busy = true;
  try {
    const response = await fetch(API.state);
    if (!response.ok) throw new Error("HTTP " + response.status);
    const next = await response.json();
    if (next?.preparation?.view?.stage !== "PreparingPlayer1") {
      throw new Error("当前准备阶段不可由玩家二接手，请新开一局");
    }
    state = next;
    lastSeed = state.seed ?? lastSeed;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    prepActiveTab = "roster";
    skillTargets = {};
    prepNotice = "";
    busy = false;
    render();
  } catch (error) {
    busy = false;
    prepNotice = "无法开始玩家二编成：" + error.message;
    render();
  }
}

function renderHandoff() {
  const root = $("prepRoot");
  root.replaceChildren();
  showPrepSurface(handoff?.seed ?? lastSeed);
  if (prepNotice) root.appendChild(el("div", "prep-notice", prepNotice));
  const wrap = el("div", "handoff");
  const card = el("div", "handoff-card");
  if (!handoff) {
    card.appendChild(el("h2", "", "等待开始一局双人热座"));
    card.appendChild(el("p", "", "选择种子并点击“新对局”：玩家一先完成编成与整备，再把设备交给玩家二。"));
    wrap.appendChild(card);
    root.appendChild(wrap);
    return;
  }
  card.appendChild(el("span", "seat-badge", "玩家一阵容已锁定 · 仅交接设备"));
  card.appendChild(el("h2", "", "请把设备交给玩家二"));
  card.appendChild(
    el("p", "", "玩家一阵容与整备目前在权威会话的私有分支里。玩家二接手前看不到玩家一角色、武器、整备或备用信息。")
  );
  card.appendChild(
    el("p", "", "接下来由玩家二在看不到对手编成的情况下选择自己任意数量的角色、格位、武器与库式整备。双方都锁定后，只翻开公开阵容。")
  );
  card.appendChild(button("我是玩家二，开始编成", resumeForPlayer1));
  wrap.appendChild(card);
  root.appendChild(wrap);
}

function prepShapeId(value) {
  if (value == null) return "";
  return typeof value === "string" ? value : value.value ?? "";
}

function prepShapeValue(value) {
  const id = prepShapeId(value);
  return id ? { value: id } : null;
}

function prepShapeName(prep, value) {
  const id = prepShapeId(value);
  return (prep.shapes ?? []).find((shape) => shape.id === id)?.name ?? id;
}

function prepLiquidName(value) {
  return value === "Yin" ? "阴液" : value === "Yang" ? "阳液" : String(value ?? "");
}

function prepSkill(prep, skillId) {
  return (prep.skills ?? []).find((skill) => skill.id === skillId) ?? null;
}

function prepNextKey(prefix, list) {
  let highest = 0;
  for (const item of list) {
    const match = new RegExp("^" + prefix + "(\\d+)$").exec(item.key ?? "");
    if (match) highest = Math.max(highest, Number(match[1]));
  }
  return prefix + (highest + 1);
}

function prepWeaponDefaults(role) {
  const allowed = (role?.weaponCategories ?? []);
  return allowed;
}

function prepResetLoadout(editor, role, prep, slotIndex = 0) {
  const world = role?.world;
  const allowed = (prep.weapons ?? []).filter((weapon) => (role?.weaponCategories ?? []).includes(weapon.category));
  const def = role?.defaults;
  editor.producers = [];
  editor.workbenches = [];
  editor.characterSkillInstanceIds = [];
  editor.currentWeaponSkillInstanceIds = [];
  editor.reserveWeaponSkillInstanceIds = [];
  editor.currentWeaponInstanceId = "";
  editor.reserveWeaponInstanceId = "";
  if (!world) return;
  const roleShape = prepShapeValue(prepShapeId(world.shape));
  const defaultProducerIds = Array.isArray(def?.producerIds) ? def.producerIds : def?.producerId ? [def.producerId] : [];
  const defaultProducers = defaultProducerIds
    .map((id) => (prep.producers ?? []).find((item) => item.definitionId === id))
    .filter(Boolean);
  if (defaultProducers.length === 0) defaultProducers.push(world.producer);
  const defaultWorkbench = (prep.workbenches ?? []).find((item) => item.definitionId === def?.workbenchId) ?? world.workbench;
  const workbench = JSON.parse(JSON.stringify(defaultWorkbench));
  workbench.acceptedLiquids = [role.liquid];
  workbench.storedLiquidType = role.liquid;
  workbench.enabled = true;
  workbench.key = "w1";
  editor.producers = defaultProducers.map((template, index) => {
    const producer = JSON.parse(JSON.stringify(template));
    if (producer.outputKind === "EmptyJar") {
      producer.liquid = "Empty";
      producer.shape = producer.shape ?? prepShapeValue(roleShape);
    } else {
      producer.liquid = role.liquid;
      producer.shape = producer.outputKind === "Jar" ? producer.shape ?? prepShapeValue(roleShape) : null;
    }
    producer.enabled = true;
    producer.key = "p" + (index + 1);
    return producer;
  });
  editor.workbenches = [workbench];
  if (def?.currentWeaponId && allowed.some((weapon) => weapon.id === def.currentWeaponId)) editor.currentWeaponId = def.currentWeaponId;
  if (def?.reserveWeaponId && allowed.some((weapon) => weapon.id === def.reserveWeaponId)) editor.reserveWeaponId = def.reserveWeaponId;
}

function prepEditorFromSlot(slot, role, seatNumber, prep, cellsPerSide) {
  const world = role?.world;
  const source = {
    producers: slot.producers ?? (world ? [world.producer] : []),
    workbenches: slot.workbenches ?? (world ? [world.workbench] : []),
  };
  return {
    characterInstanceId: slot.characterInstanceId ?? slot.CharacterInstanceId ?? "",
    roleId: slot.roleId ?? "",
    cell: slot.cell ?? seatNumber * cellsPerSide + slot.slotIndex + 1,
    currentWeaponId: slot.currentWeaponId ?? role?.defaults?.currentWeaponId ?? "",
    reserveWeaponId: slot.reserveWeaponId ?? role?.defaults?.reserveWeaponId ?? "",
    currentWeaponInstanceId: slot.currentWeaponInstanceId ?? slot.CurrentWeaponInstanceId ?? "",
    reserveWeaponInstanceId: slot.reserveWeaponInstanceId ?? slot.ReserveWeaponInstanceId ?? "",
    producers: prepUnwrapSelections(source.producers, "p"),
    workbenches: prepUnwrapSelections(source.workbenches, "w"),
    characterSkillInstanceIds: [...(slot.characterSkillInstanceIds ?? slot.CharacterSkillInstanceIds ?? [])],
    currentWeaponSkillInstanceIds: [...(slot.currentWeaponSkillInstanceIds ?? slot.CurrentWeaponSkillInstanceIds ?? [])],
    reserveWeaponSkillInstanceIds: [...(slot.reserveWeaponSkillInstanceIds ?? slot.ReserveWeaponSkillInstanceIds ?? [])],
  };
}

function prepUnwrapSelections(items, prefix) {
  return (items ?? []).map((item, index) => {
    const definition = JSON.parse(JSON.stringify(item.definition ?? item));
    return { ...definition, key: item.key ?? prefix + (index + 1), enabled: item.enabled !== false };
  });
}

function ensurePrepEditing(slots, seatNumber, prep, cellsPerSide) {
  for (const slot of slots) {
    if (slot.roleId || Object.prototype.hasOwnProperty.call(prepEditing, slot.slotIndex)) continue;
    prepEditing[slot.slotIndex] = prepEditorFromSlot(slot, null, seatNumber, prep, cellsPerSide);
  }
}

function startEditingSlot(slot, seatNumber) {
  const view = state.preparation.view;
  const prep = state.preparation;
  const character = (state.characterCollection?.characters ?? [])
    .find((item) => item.characterInstanceId === slot.characterInstanceId);
  const source = character?.loadout
    ? { ...character.loadout, characterInstanceId: character.characterInstanceId, roleId: character.roleId, slotIndex: slot.slotIndex, cell: slot.cell }
    : slot;
  const role = (prep.roles ?? []).find((item) => item.id === (source.roleId ?? slot.roleId)) ?? null;
  prepEditing[slot.slotIndex] = prepEditorFromSlot(source, role, seatNumber, prep, view.cellsPerSide);
  render();
}

function prepSelect(labelText, value, options, onChange, wide, className) {
  const label = el("label", (wide ? "wide " : "") + (className ?? ""));
  label.appendChild(el("span", "", labelText));
  const select = el("select");
  for (const option of options) {
    const node = el("option", "", option.label);
    node.value = option.value == null ? "" : String(option.value);
    if (node.value === String(value ?? "")) node.selected = true;
    if (option.disabled) node.disabled = true;
    select.appendChild(node);
  }
  select.addEventListener("change", () => onChange(select.value));
  label.appendChild(select);
  return label;
}

function prepOptionalNumber(labelText, value, onChange, step = 1, minimum = 0) {
  const label = el("label", "prep-field");
  label.appendChild(el("span", "", labelText));
  const input = el("input");
  input.type = "number";
  input.step = String(step);
  input.min = String(minimum);
  input.value = value == null ? "" : String(value);
  input.placeholder = "继承技能模板";
  input.addEventListener("input", () => {
    if (input.value === "") { onChange(null); return; }
    const number = Number(input.value);
    if (Number.isFinite(number) && number >= minimum) onChange(number);
  });
  label.appendChild(input);
  return label;
}

function prepNumber(labelText, value, onChange, minimum) {
  const label = el("label", "prep-field");
  label.appendChild(el("span", "", labelText));
  const input = el("input");
  input.type = "number";
  input.step = "1";
  input.min = String(minimum ?? 0);
  input.value = String(value ?? 0);
  input.addEventListener("input", () => {
    if (input.value === "") return;
    const number = Number(input.value);
    if (Number.isInteger(number) && number >= (minimum ?? 0)) onChange(number);
  });
  label.appendChild(input);
  return label;
}

function prepCheck(labelText, checked, onChange, title) {
  const label = el("label", "prep-check");
  if (title) label.title = title;
  const input = el("input");
  input.type = "checkbox";
  input.checked = !!checked;
  input.addEventListener("change", () => onChange(input.checked));
  label.appendChild(input);
  label.appendChild(el("span", "", labelText));
  return label;
}

function prepShapeChecks(prep, selectedValues, onChange) {
  const wrap = el("div", "shape-checks");
  const selected = selectedValues.map(prepShapeId);
  for (const shape of prep.shapes ?? []) {
    wrap.appendChild(
      prepCheck(shape.name, selected.includes(shape.id), (checked) => onChange(shape.id, checked))
    );
  }
  return wrap;
}

function prepLibraryAdd(prep, labelText, options, buttonText, onAdd, disabled) {
  const wrap = el("div", "library-add");
  const select = el("select");
  for (const option of options) {
    const node = el("option", "", option.label);
    node.value = option.value;
    if (option.disabled) node.disabled = true;
    select.appendChild(node);
  }
  const add = button(buttonText, () => {
    if (!select.value) return;
    onAdd(select.value);
  });
  add.disabled = !!disabled;
  wrap.appendChild(select);
  wrap.appendChild(add);
  return wrap;
}

function prepProducerWire(item) {
  return {
    definitionId: item.definitionId,
    intervalTicks: item.intervalTicks,
    outputKind: item.outputKind,
    amountPerCycle: item.amountPerCycle,
    bufferCapacity: item.bufferCapacity,
    shape: item.outputKind === "Jar" || item.outputKind === "EmptyJar" ? prepShapeValue(item.shape) : null,
    liquid: item.liquid,
  };
}

function prepWorkbenchWire(item) {
  return {
    definitionId: item.definitionId,
    slot: item.slot,
    jarCapacity: item.jarCapacity,
    liquidCapacity: item.liquidCapacity,
    mainShapes: (item.mainShapes ?? []).map(prepShapeValue).filter(Boolean),
    extraShapes: (item.extraShapes ?? []).map(prepShapeValue).filter(Boolean),
    acceptedLiquids: [item.storedLiquidType ?? item.acceptedLiquids?.[0]],
    storedLiquidType: item.storedLiquidType,
    storedLiquidCount: item.storedLiquidCount,
  };
}

async function savePrepSlot(slot, editor, view) {
  if (busy) return;
  const role = (state.preparation.roles ?? []).find((item) => item.id === editor.roleId);
  if (!editor.characterInstanceId || !editor.roleId || !editor.currentWeaponId || !editor.reserveWeaponId) {
    prepNotice = "保存前请补齐角色、当前武器与备用武器。战场位置请在「战场布阵」中单独安排。";
    render();
    return;
  }
  const sameRole = (view.draftSlots ?? []).some((item) =>
    item.slotIndex !== slot.slotIndex && item.roleId === editor.roleId);
  if (sameRole) {
    prepNotice = "同一方玩家阵容内角色模板不可重复；可在我的角色队伍中保留多个同模板个体，但同场只能上场一个。";
    render();
    return;
  }
  if (editor.currentWeaponInstanceId && editor.reserveWeaponInstanceId
      && editor.currentWeaponInstanceId === editor.reserveWeaponInstanceId) {
    prepNotice = "当前武器与备用武器必须引用两个不同的武器个体；可以使用相同武器模板的两个独立个体。";
    render();
    return;
  }
  const producers = editor.producers.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: { ...prepProducerWire(item), liquid: item.outputKind === "EmptyJar" ? "Empty" : role.liquid },
  }));
  const workbenches = editor.workbenches.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: prepWorkbenchWire({ ...item, storedLiquidType: role.liquid }),
  }));
  const selection = {
    characterInstanceId: editor.characterInstanceId,
    roleId: editor.roleId,
    cell: 0,
    currentWeaponId: editor.currentWeaponId,
    reserveWeaponId: editor.reserveWeaponId,
    producers,
    workbenches,
    characterSkillInstanceIds: editor.characterSkillInstanceIds ?? [],
    currentWeaponSkillInstanceIds: editor.currentWeaponSkillInstanceIds ?? [],
    reserveWeaponSkillInstanceIds: editor.reserveWeaponSkillInstanceIds ?? [],
  };
  if (editor.currentWeaponInstanceId) selection.currentWeaponInstanceId = editor.currentWeaponInstanceId;
  if (editor.reserveWeaponInstanceId) selection.reserveWeaponInstanceId = editor.reserveWeaponInstanceId;
  await submitPreparation({
    operation: "SetSlot",
    revision: view.revision,
    slotIndex: slot.slotIndex,
    selection,
  });
}

async function configureSkillOrders(skillInstanceId, orders) {
  const view = state.preparation?.view;
  if (!view) return;
  await submitPreparation({
    operation: "ConfigureSkillOrders",
    revision: view.revision,
    skillInstanceId,
    skillOrders: orders,
  });
}

function prepSkillOrdersWire(skill) {
  return (skill.orders ?? []).map((order) => ({
    id: order.id,
    enabled: order.enabled !== false,
    requirements: (order.requirements ?? []).map((req) => ({
      shape: prepShapeValue(prepShapeId(req.shape)),
      liquid: req.liquid,
      count: Number(req.count),
    })),
  }));
}

function prepOrderLevelSummary(order) {
  if (!order.resolvedLevel) return "未达 Lv.1 门槛：交付后不触发技能";
  const effect = order.resolvedTier;
  if (!effect) return `触发 Lv.${order.resolvedLevel}`;
  return `触发 Lv.${order.resolvedLevel} · ${effect.effect === "Heal" ? "治疗" : "伤害"} ${effect.value} · 射程 ${effect.range} · ${effect.targetMode}/${effect.maxTargets}`;
}

function prepSkillEquipmentEditor(prep, editor, role) {
  const section = el("section", "loadout-section");
  section.hidden = false;
  const inventory = prep.view?.skillInventory ?? [];
  const currentWeapon = (prep.weapons ?? []).find((weapon) => weapon.id === editor.currentWeaponId);
  const reserveWeapon = (prep.weapons ?? []).find((weapon) => weapon.id === editor.reserveWeaponId);
  const groups = [
    { label: "角色技能槽", kind: "Character", capacity: role.skillSlotCapacity ?? 1, property: "characterSkillInstanceIds" },
    { label: "当前武器技能槽", kind: "Weapon", capacity: currentWeapon?.skillSlotCapacity ?? 0, property: "currentWeaponSkillInstanceIds" },
    { label: "备用武器技能槽", kind: "Weapon", capacity: reserveWeapon?.skillSlotCapacity ?? 0, property: "reserveWeaponSkillInstanceIds" },
  ];
  const head = el("div", "loadout-head");
  const installedCount = groups.reduce((sum, group) => sum + (editor[group.property] ?? []).length, 0);
  head.appendChild(el("b", "", `技能槽与订单配置 · 已安装 ${installedCount}`));
  section.appendChild(head);
  section.appendChild(el("div", "loadout-sub", `每名玩家拥有 ${inventory.length} 个独立技能实例。把技能实例放入槽位会将它从原槽位取走（同一实例只存在于一个位置，不复制）。每个技能实例的订单槽由你手动配置需求；交付订单时按需求总 Jar 数达到的最高等级触发 Lv.1/2/3 效果。`));

  for (const group of groups) {
    const card = el("div", "loadout-item");
    const ids = [...(editor[group.property] ?? [])];
    const groupHead = el("div", "loadout-item-head");
    groupHead.appendChild(el("strong", "", group.label));
    groupHead.appendChild(el("span", "mono muted", `${ids.length} / ${group.capacity}`));
    card.appendChild(groupHead);
    if (group.capacity < 1) {
      card.appendChild(el("div", "loadout-empty", "该个体没有可安装技能的槽位。"));
    } else {
      for (let slotIndex = 0; slotIndex < group.capacity; slotIndex++) {
        const currentId = ids[slotIndex] ?? "";
        const options = [{ value: "", label: "空槽" }].concat(
          inventory.filter((skill) => skill.kind === group.kind).map((skill) => {
            const otherSlot = groups.some((other) => (editor[other.property] ?? []).some((id, index) =>
              id === skill.instanceId && !(other.property === group.property && index === slotIndex)));
            return {
              value: skill.instanceId,
              label: `${skill.name} · ${skill.definitionId} · ${(skill.orders ?? []).length} 个订单${otherSlot ? "（将从原槽位移入此槽）" : ""}`,
            };
          })
        );
        card.appendChild(prepSelect(`槽位 ${slotIndex + 1}`, currentId, options, (value) => {
          const next = [...(editor[group.property] ?? [])];
          if (value === "") next.splice(slotIndex, 1);
          else next[slotIndex] = value;
          editor[group.property] = next.filter(Boolean);
          render();
        }));
      }
    }
    section.appendChild(card);
  }

  const orderHead = el("div", "loadout-head");
  orderHead.appendChild(el("b", "", "技能实例的订单槽（手动配置需求）"));
  section.appendChild(orderHead);
  section.appendChild(el("div", "loadout-sub", "订单属于技能实例本身：每份订单实例可以启用/停用，需求由你逐条配置形状、液性与数量。订单交付成功后才触发技能；总 Jar 数只决定触发等级，不消耗技能实例。"));
  if (!inventory.length) {
    section.appendChild(el("div", "loadout-empty", "当前没有拥有的技能实例。"));
    return section;
  }
  for (const skill of inventory) {
    const card = el("div", "loadout-item");
    card.dataset.skillInstanceId = skill.instanceId;
    const cardHead = el("div", "loadout-item-head");
    cardHead.appendChild(el("strong", "", `${skill.name} · ${skill.kind === "Character" ? "角色技能" : "武器技能"}`));
    cardHead.appendChild(el("span", "mono muted", `${skill.definitionId} · ${skill.instanceId}`));
    card.appendChild(cardHead);
    const tiers = [...(skill.definition?.powerTiers ?? [])].sort((a, b) => a.level - b.level);
    card.appendChild(el("div", "loadout-sub skill-tier-archive", "技能等级定义：" + tiers.map((tier) =>
      `Lv.${tier.level} ≥ ${tier.minimumTotalJars} Jar · ${tier.effect === "Heal" ? "治疗" : "伤害"} ${tier.value} · 射程 ${tier.range} · ${tier.targetMode}/${tier.maxTargets} · ${tier.targetSide}${tier.allowSelf ? "（可对自己）" : ""}`
    ).join("；")));
    const orders = skill.orders ?? [];
    if (!orders.length) card.appendChild(el("div", "loadout-empty", "订单槽为空：尚未配置订单，技能当前不会触发。"));
    for (const order of orders) {
      const row = el("div", "loadout-item skill-order-card");
      const rowHead = el("div", "loadout-item-head");
      rowHead.appendChild(el("strong", "", `订单实例 ${order.id}`));
      rowHead.appendChild(el("span", "mono muted", `总需求 ${order.totalJars} Jar · ${prepOrderLevelSummary(order)}`));
      row.appendChild(rowHead);
      row.appendChild(prepCheck("启用此订单", order.enabled !== false, async (checked) => {
        const wire = prepSkillOrdersWire(skill);
        await configureSkillOrders(skill.instanceId, wire.map((item) => item.id === order.id ? { ...item, enabled: checked } : item));
      }));
      (order.requirements ?? []).forEach((req, reqIndex) => {
        const reqRow = el("div", "requirement-row");
        const shapeValue = prepShapeId(req.shape);
        reqRow.appendChild(prepSelect("形状", shapeValue, (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), async (value) => {
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].shape = prepShapeValue(value);
          await configureSkillOrders(skill.instanceId, wire);
        }));
        reqRow.appendChild(prepSelect("液性", req.liquid, [{ value: "Yin", label: "阴液" }, { value: "Yang", label: "阳液" }, { value: "Empty", label: "空罐" }], async (value) => {
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].liquid = value;
          await configureSkillOrders(skill.instanceId, wire);
        }));
        const countLabel = el("label", "prep-field");
        countLabel.appendChild(el("span", "", "数量"));
        const countInput = document.createElement("input");
        countInput.type = "number";
        countInput.min = "1";
        countInput.step = "1";
        countInput.value = String(req.count ?? 1);
        countInput.addEventListener("change", async () => {
          const count = Number(countInput.value);
          if (!Number.isInteger(count) || count < 1) { countInput.value = String(req.count ?? 1); return; }
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].count = count;
          await configureSkillOrders(skill.instanceId, wire);
        });
        countLabel.appendChild(countInput);
        reqRow.appendChild(countLabel);
        reqRow.appendChild(button("移除需求", async () => {
          if ((order.requirements ?? []).length <= 1) { prepNotice = "每份订单至少保留一条资源需求。"; render(); return; }
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements.splice(reqIndex, 1);
          await configureSkillOrders(skill.instanceId, wire);
        }, "ghost small"));
        row.appendChild(reqRow);
      });
      row.appendChild(el("div", "loadout-sub", `${prepOrderLevelSummary(order)}；交付成功后才结算技能效果。`));
      row.appendChild(button("＋ 添加需求", async () => {
        const wire = prepSkillOrdersWire(skill);
        const target = wire.find((item) => item.id === order.id);
        const used = new Set(target.requirements.map((item) => prepShapeId(item.shape) + "|" + item.liquid));
        const shape = (prep.shapes ?? []).find((item) => !used.has(item.id + "|" + (role?.liquid ?? "Yin")));
        if (!shape) { prepNotice = "该液性下所有形状都已有需求，请修改现有需求。"; render(); return; }
        target.requirements.push({ shape: prepShapeValue(shape.id), liquid: role?.liquid ?? "Yin", count: 1 });
        await configureSkillOrders(skill.instanceId, wire);
      }, "secondary small"));
      row.appendChild(button("删除订单", async () => {
        const wire = prepSkillOrdersWire(skill).filter((item) => item.id !== order.id);
        await configureSkillOrders(skill.instanceId, wire);
      }, "ghost small"));
      card.appendChild(row);
    }
    card.appendChild(button("＋ 添加订单实例", async () => {
      const wire = prepSkillOrdersWire(skill);
      let index = 1;
      while (wire.some((item) => item.id === `order-${index}`)) index++;
      const shape = (prep.shapes ?? [])[0];
      if (!shape) return;
      wire.push({
        id: `order-${index}`,
        enabled: true,
        requirements: [{ shape: prepShapeValue(shape.id), liquid: role?.liquid ?? "Yin", count: 2 }],
      });
      await configureSkillOrders(skill.instanceId, wire);
    }, "secondary small"));
    section.appendChild(card);
  }
  return section;
}

function prepEditorManagers(slot, editor, role, activeTab = "resources") {
  const prep = state.preparation;
  const wrap = el("div", "loadout-stack");
  if (!role) {
    wrap.appendChild(el("div", "role-skill-hint", "选择角色后，将预填该角色的出厂默认整备；也可以从库覆盖或全部清空。"));
    return wrap;
  }
  const world = role.world;
  const liquid = role.liquid;
  const roleShape = prepShapeId(world.shape);
  const skillEquipment = prepSkillEquipmentEditor(prep, editor, role);
  skillEquipment.hidden = activeTab !== "skills";
  wrap.appendChild(skillEquipment);

  // ── 生产器 ────────────────────────────────────────────────
  const prod = el("section", "loadout-section");
  prod.hidden = activeTab !== "resources";
  const prodHead = el("div", "loadout-head");
  prodHead.appendChild(el("b", "", `生产器 · ${editor.producers.length}`));
  prodHead.appendChild(button("清空", () => { editor.producers = []; render(); }, "ghost small"));
  prod.appendChild(prodHead);
  prod.appendChild(el("div", "loadout-sub", `预装罐与散装液沿用角色的${prepLiquidName(liquid)}；空罐不装液。新实例从生产器库选取，可覆盖参数、暂停或删除。`));
  for (const item of editor.producers) {
    const row = el("div", "loadout-item");
    const rowHead = el("div", "loadout-item-head");
    rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
    rowHead.appendChild(el("span", "mono muted", item.definitionId));
    row.appendChild(rowHead);
    row.appendChild(editor.producers.length && prepCheck("启用（取消即暂停）", item.enabled !== false, (checked) => { item.enabled = checked; render(); }));
    const grid = el("div", "loadout-fields");
    grid.appendChild(prepNumber("周期 tick", item.intervalTicks, (value) => { item.intervalTicks = value; }, 1));
    grid.appendChild(prepNumber("每周期产量", item.amountPerCycle, (value) => { item.amountPerCycle = value; }, 1));
    grid.appendChild(prepNumber("缓冲容量", item.bufferCapacity, (value) => { item.bufferCapacity = value; }, 1));
    grid.appendChild(prepSelect("产物", item.outputKind, [{ value: "EmptyJar", label: "空罐" }, { value: "Liquid", label: "散装液" }, { value: "Jar", label: "预装罐" }], (value) => {
      item.outputKind = value;
      item.shape = value === "Jar" || value === "EmptyJar" ? prepShapeValue(item.shape ?? roleShape) : null;
      item.liquid = value === "EmptyJar" ? "Empty" : liquid;
      render();
    }));
    if (item.outputKind === "Jar" || item.outputKind === "EmptyJar") {
      grid.appendChild(prepSelect("罐形状", prepShapeId(item.shape) || roleShape, (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), (value) => { item.shape = prepShapeValue(value); render(); }));
    }
    row.appendChild(grid);
    row.appendChild(el("div", "loadout-sub", item.outputKind === "EmptyJar" ? "空罐：产出时不带液体；只按形状与工作台／改形规则配合。" : `固定液性：${prepLiquidName(liquid)}`));
    row.appendChild(button("删除此生产器", () => { editor.producers.splice(editor.producers.indexOf(item), 1); render(); }, "ghost small"));
    prod.appendChild(row);
  }
  const usedProducers = new Set(editor.producers.map((item) => item.definitionId));
  const producerOptions = (prep.producers ?? []).map((item) => {
    const used = usedProducers.has(item.definitionId);
    return {
      value: item.definitionId,
      label: `${item.definitionId} · ${producerOutputLabel(item.outputKind)}${item.shape ? " " + prepShapeName(prep, item.shape) : ""} · 周期${item.intervalTicks}/产${item.amountPerCycle}/缓冲${item.bufferCapacity}${used ? "（已选）" : ""}`,
      disabled: used,
    };
  });
  prod.appendChild(prepLibraryAdd(
    prep, "生产器库", producerOptions,
    "＋ 从生产器库添加", (definitionId) => {
      const source = (prep.producers ?? []).find((item) => item.definitionId === definitionId);
      if (!source) return;
      if (usedProducers.has(definitionId)) { prepNotice = "同一角色每个生产器库模板至多安装一个实例。"; render(); return; }
      const item = JSON.parse(JSON.stringify(source));
      item.liquid = item.outputKind === "EmptyJar" ? "Empty" : liquid;
      item.enabled = true;
      item.shape = item.outputKind === "Jar" || item.outputKind === "EmptyJar" ? prepShapeValue(prepShapeId(item.shape) || roleShape) : null;
      item.key = prepNextKey("p", editor.producers);
      editor.producers.push(item);
      prepNotice = "";
      render();
    }, producerOptions.every((option) => option.disabled)
  ));
  wrap.appendChild(prod);

  // ── 工作台 ────────────────────────────────────────────────
  const bench = el("section", "loadout-section");
  bench.hidden = activeTab !== "resources";
  const benchHead = el("div", "loadout-head");
  benchHead.appendChild(el("b", "", `工作台 · ${editor.workbenches.length}`));
  benchHead.appendChild(button("清空", () => { editor.workbenches = []; render(); }, "ghost small"));
  bench.appendChild(benchHead);
  bench.appendChild(el("div", "loadout-sub", "每单位至多一主一副；容量、罐/液存量与形状集合均可改。阴阳液性固定为角色规则，五行只约束罐/工作台形状。"));
  for (const item of editor.workbenches) {
    const row = el("div", "loadout-item");
    const rowHead = el("div", "loadout-item-head");
    rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
    rowHead.appendChild(el("span", "mono muted", item.definitionId));
    row.appendChild(rowHead);
    row.appendChild(prepCheck("启用", item.enabled !== false, (checked) => { item.enabled = checked; render(); }));
    const grid = el("div", "loadout-fields");
    grid.appendChild(prepSelect("占据槽", item.slot, [{ value: "Main", label: "主工作台" }, { value: "Secondary", label: "副工作台" }], (value) => { item.slot = value; render(); }));
    grid.appendChild(prepNumber("罐容量", item.jarCapacity, (value) => { item.jarCapacity = value; }, 1));
    grid.appendChild(prepNumber("液容量", item.liquidCapacity, (value) => { item.liquidCapacity = value; }, 1));
    grid.appendChild(prepNumber("已存液量", item.storedLiquidCount, (value) => { item.storedLiquidCount = value; }, 0));
    row.appendChild(grid);
    row.appendChild(el("div", "loadout-sub", `当前存液：${prepLiquidName(liquid)}（规则固定）`));
    row.appendChild(el("div", "loadout-sub", "主形状（工作台核心，至少 1 个）"));
    row.appendChild(prepShapeChecks(prep, item.mainShapes ?? [], (shapeId, checked) => {
      const current = (item.mainShapes ?? []).map(prepShapeId);
      if (checked) {
        item.mainShapes = current.includes(shapeId) ? current : current.concat(shapeId);
        item.extraShapes = (item.extraShapes ?? []).map(prepShapeId).filter((id) => id !== shapeId);
      } else if (current.length <= 1) {
        prepNotice = "主形状至少保留一个；可先添加其他主形状。"; render(); return;
      } else {
        item.mainShapes = current.filter((id) => id !== shapeId);
      }
      render();
    }));
    row.appendChild(el("div", "loadout-sub", "额外形状（不能与主形状重复）"));
    row.appendChild(prepShapeChecks(prep, item.extraShapes ?? [], (shapeId, checked) => {
      const current = (item.extraShapes ?? []).map(prepShapeId);
      if (checked) {
        if ((item.mainShapes ?? []).map(prepShapeId).includes(shapeId)) {
          prepNotice = "额外形状不能与主形状重复，请先把该形状从主形状移除。"; render(); return;
        }
        item.extraShapes = current.concat(shapeId);
      } else {
        item.extraShapes = current.filter((id) => id !== shapeId);
      }
      render();
    }));
    row.appendChild(button("删除此工作台", () => { editor.workbenches.splice(editor.workbenches.indexOf(item), 1); render(); }, "ghost small"));
    bench.appendChild(row);
  }
  const usedWorkbenches = new Set(editor.workbenches.map((item) => item.definitionId));
  const workbenchOptions = (prep.workbenches ?? []).map((item) => {
    const used = usedWorkbenches.has(item.definitionId);
    return {
      value: item.definitionId,
      label: `${item.definitionId} · 主[${(item.mainShapes ?? []).map((s) => prepShapeName(prep, s)).join("/")}]${used ? "（已选）" : ""}`,
      disabled: used,
    };
  });
  if (editor.workbenches.length < 2) {
    bench.appendChild(prepLibraryAdd(
      prep, "工作台库", workbenchOptions,
      "＋ 从工作台库添加", (definitionId) => {
        const source = (prep.workbenches ?? []).find((item) => item.definitionId === definitionId);
        if (!source) return;
        if (editor.workbenches.length >= 2) { prepNotice = "每单位至多一主一副两个工作台。"; render(); return; }
        if (usedWorkbenches.has(definitionId)) { prepNotice = "同一角色每个工作台库模板至多安装一个实例。"; render(); return; }
        const item = JSON.parse(JSON.stringify(source));
        const used = editor.workbenches.map((entry) => entry.slot);
        item.slot = !used.includes("Main") ? "Main" : (item.slot === "Secondary" ? "Secondary" : (!used.includes("Secondary") ? "Secondary" : item.slot));
        item.acceptedLiquids = [liquid];
        item.storedLiquidType = liquid;
        item.enabled = true;
        item.key = prepNextKey("w", editor.workbenches);
        editor.workbenches.push(item);
        prepNotice = "";
        render();
      }, workbenchOptions.every((option) => option.disabled)
    ));
  }
  if (editor.workbenches.length === 0) bench.appendChild(el("div", "loadout-empty", "未配置工作台：该角色可获得资源，但没有罐成形/工作台处理能力。"));
  wrap.appendChild(bench);

  return wrap;
}

function prepLoadoutSummary(prep, slot) {
  const producers = slot.producers ?? [];
  const benches = slot.workbenches ?? [];
  const skillCount = (slot.characterSkillInstanceIds ?? []).length
    + (slot.currentWeaponSkillInstanceIds ?? []).length
    + (slot.reserveWeaponSkillInstanceIds ?? []).length;
  const parts = [`生产器 ${producers.length}`, `工作台 ${benches.length}`, `技能实例 ${skillCount}`];
  const line = `整备：${parts.join(" · ")}`;
  const detail = producers.map((item) => item.definition?.definitionId).concat(benches.map((item) => item.definition?.definitionId)).filter(Boolean);
  return { line, detail };
}

function buildDraftSlot(slot, seatNumber, prep, view, activeTab = "roster") {
  const editor = prepEditing[slot.slotIndex];
  const card = el("div", "roster-slot " + (seatNumber === 0 ? "p0" : "p1"));
  const title = el("div", "slot-title");
  title.appendChild(el("b", "", `槽位 ${slot.slotIndex + 1}`));
  title.appendChild(el("span", "", `单位 #${seatNumber * view.cellsPerSide + slot.slotIndex + 1}`));
  card.appendChild(title);

  if (!editor && slot.roleId) {
    const saved = el("div", "slot-saved");
    saved.appendChild(el("div", ""));
    saved.lastChild.appendChild(el("strong", "", slot.roleName ?? slot.roleId));
    saved.appendChild(el("div", "", `角色个体 ${slot.characterInstanceId ?? slot.roleInstanceId ?? ""} 已保存 · 等待战场布阵`));
    saved.appendChild(el("div", "", `当前：${slot.currentWeaponName ?? slot.currentWeaponId}`));
    saved.appendChild(el("div", "private", `备用：${slot.reserveWeaponName ?? slot.reserveWeaponId}（仅本席可见）`));
    const summary = prepLoadoutSummary(prep, slot);
    saved.appendChild(el("div", "role-skill-hint", summary.line));
    if (summary.detail.length) saved.appendChild(el("div", "loadout-detail mono", summary.detail.join(" · ")));
    card.appendChild(saved);
    const controls = el("div", "slot-controls");
    controls.appendChild(button("修改此槽位", () => startEditingSlot(slot, seatNumber), "secondary small"));
    controls.appendChild(button("清空此槽位", () => submitPreparation({ operation: "ClearSlot", revision: view.revision, slotIndex: slot.slotIndex }), "ghost small"));
    card.appendChild(controls);
    return card;
  }

  if (!editor) return card;
  const role = (prep.roles ?? []).find((item) => item.id === editor.roleId) ?? null;
  const allowedWeapons = role ? (prep.weapons ?? []).filter((weapon) => (role.weaponCategories ?? []).includes(weapon.category)) : [];
  const form = el("div", "slot-form");
  const rosterFields = el("div", "prep-tab-fields");
  rosterFields.hidden = activeTab !== "roster";
  const ownedCharacters = state.characterCollection?.characters ?? [];
  const assignedElsewhere = new Set((state.preparation?.view?.draftSlots ?? [])
    .filter((item) => item.slotIndex !== slot.slotIndex && item.characterInstanceId)
    .map((item) => item.characterInstanceId));
  const characterOptions = [{ value: "", label: "选择我的角色个体" }].concat(
    ownedCharacters.map((item) => ({
      value: item.characterInstanceId,
      label: `${item.name} · ${item.roleName} · ${item.characterInstanceId.slice(-8)}`,
      disabled: assignedElsewhere.has(item.characterInstanceId) && item.characterInstanceId !== editor.characterInstanceId,
    }))
  );
  rosterFields.appendChild(prepSelect("我的角色个体（引用收藏中的原实例）", editor.characterInstanceId, characterOptions, (value) => {
    const character = ownedCharacters.find((item) => item.characterInstanceId === value);
    if (!character) {
      editor.characterInstanceId = "";
      editor.roleId = "";
      prepNotice = "";
      render();
      return;
    }

    const nextRole = (prep.roles ?? []).find((item) => item.id === character.roleId);
    if (!nextRole) {
      prepNotice = "收藏中的角色模板已不存在，不能加入本场队伍。";
      render();
      return;
    }

    editor.characterInstanceId = character.characterInstanceId;
    editor.roleId = character.roleId;
    if (character.loadout) {
      const savedEditor = prepEditorFromSlot({
        ...character.loadout,
        characterInstanceId: character.characterInstanceId,
        roleId: character.roleId,
        slotIndex: slot.slotIndex,
        cell: slot.cell,
      }, nextRole, seatNumber, prep, view.cellsPerSide);
      Object.assign(editor, savedEditor);
    } else {
      editor.currentWeaponId = "";
      editor.reserveWeaponId = "";
      prepResetLoadout(editor, nextRole, prep, slot.slotIndex);
      const allowed = nextRole.weaponCategories ?? [];
      const defaultCurrent = nextRole.defaults?.currentWeaponId;
      editor.currentWeaponId = allowed.includes(defaultCurrent) ? defaultCurrent : (prep.weapons.find((weapon) => weapon.category === allowed[0])?.id ?? "");
      const defaultReserve = nextRole.defaults?.reserveWeaponId;
      editor.reserveWeaponId = allowed.includes(defaultReserve)
        ? defaultReserve
        : (prep.weapons.find((weapon) => weapon.category === allowed[0])?.id ?? "");
      editor.currentWeaponInstanceId = "";
      editor.reserveWeaponInstanceId = "";
    }
    prepNotice = "";
    render();
  }, true));
  if (role) {
    const owned = (state.characterCollection?.characters ?? []).find((item) => item.characterInstanceId === editor.characterInstanceId);
    rosterFields.appendChild(buildCharacterProfile(prep, {
      role,
      characterInstanceId: editor.characterInstanceId,
      name: owned?.name ?? role.name,
      loadout: {
        currentWeaponId: editor.currentWeaponId,
        reserveWeaponId: editor.reserveWeaponId,
        currentWeaponInstanceId: editor.currentWeaponInstanceId,
        reserveWeaponInstanceId: editor.reserveWeaponInstanceId,
        producers: editor.producers,
        workbenches: editor.workbenches,
        characterSkillInstanceIds: editor.characterSkillInstanceIds ?? [],
        currentWeaponSkillInstanceIds: editor.currentWeaponSkillInstanceIds ?? [],
        reserveWeaponSkillInstanceIds: editor.reserveWeaponSkillInstanceIds ?? [],
      },
    }));
  }
  rosterFields.appendChild(el("div", "prep-tab-hint", "这里建立的是角色个体：角色模板、武器个体、技能槽、资源系统配置。技能订单在技能实例自身的订单槽中配置；战场位置请保存角色后到「战场布阵」单独安排。"));
  form.appendChild(rosterFields);

  const weaponFields = el("div", "prep-tab-fields");
  weaponFields.hidden = activeTab !== "weapons";
  weaponFields.appendChild(el("div", "role-skill-hint", role
    ? `当前角色允许的武器类别：${(role.weaponCategories ?? []).join("、")}。当前武器与备用武器可以使用相同模板，但必须是两个不同的武器个体；战斗中仅当前武器提供可用技能。`
    : "请先在「角色与阵容」页选择角色，系统才会显示该角色允许装备的武器。"));
  const weaponOptions = [{ value: "", label: role ? "选择武器" : "先选角色" }].concat(allowedWeapons.map((weapon) => ({ value: weapon.id, label: `${weapon.name}（${weapon.category}）` })));
  const reserveOptions = weaponOptions;
  weaponFields.appendChild(prepSelect("当前武器", editor.currentWeaponId, weaponOptions, (value) => { editor.currentWeaponId = value; editor.currentWeaponInstanceId = ""; editor.currentWeaponSkillInstanceIds = []; render(); }));
  weaponFields.appendChild(prepSelect("备用武器（仅本席可见）", editor.reserveWeaponId, reserveOptions, (value) => { editor.reserveWeaponId = value; editor.reserveWeaponInstanceId = ""; editor.reserveWeaponSkillInstanceIds = []; render(); }));
  const renderWeaponInstance = (weaponId, titleText, instanceId) => {
    const weapon = allowedWeapons.find((item) => item.id === weaponId);
    if (!weapon) return;
    const detail = el("div", "loadout-item");
    detail.appendChild(el("strong", "", `${titleText} · ${weapon.name}`));
    detail.appendChild(el("div", "loadout-sub", `武器实例：${instanceId ?? "待生成实例"} · 类型：${weapon.category} · 技能容量：${weapon.skillSlotCapacity ?? 1}`));
    detail.appendChild(el("div", "loadout-sub", `武器属性：伤害 ${weapon.damagePerHit} × ${weapon.hitCount} · 射程 ${weapon.range} · 目标模式 ${weapon.targetMode} · 重量 ${weapon.weight}`));
    weaponFields.appendChild(detail);
  };
  renderWeaponInstance(editor.currentWeaponId, "当前武器个体", editor.currentWeaponInstanceId);
  renderWeaponInstance(editor.reserveWeaponId, "备用武器个体", editor.reserveWeaponInstanceId);
  form.appendChild(weaponFields);
  card.appendChild(form);
  if (activeTab === "resources" || activeTab === "skills") {
    card.appendChild(prepEditorManagers(slot, editor, role, activeTab));
  } else {
    card.appendChild(el("div", "prep-tab-hint", activeTab === "roster"
      ? "完成角色与格位选择后，切换到「武器配置」选择当前武器和备用武器。"
      : "在这里为所选角色配置当前武器与备用武器；资源与技能配置位于其他工作区。"));
  }
  const controls = el("div", "slot-controls");
  controls.appendChild(button("保存此槽位", () => savePrepSlot(slot, editor, view), "small"));
  if (role) {
    controls.appendChild(button("恢复出厂默认整备", () => {
      prepResetLoadout(editor, role, prep, slot.slotIndex);
      prepNotice = "";
      render();
    }, "secondary small"));
  }
  if (slot.roleId) {
    controls.appendChild(button("取消修改", () => { delete prepEditing[slot.slotIndex]; prepNotice = ""; render(); }, "secondary small"));
  }
  card.appendChild(controls);
  return card;
}

function buildFormationSlot(slot, seatNumber, prep, view) {
  const card = el("div", "roster-slot formation-slot " + (seatNumber === 0 ? "p0" : "p1"));
  card.appendChild(el("div", "slot-title", ""));
  const title = card.lastChild;
  title.appendChild(el("b", "", `参战角色 ${slot.slotIndex + 1}`));
  title.appendChild(el("span", "", `单位 #${seatNumber * view.cellsPerSide + slot.slotIndex + 1}`));
  if (!slot.roleId) {
    card.appendChild(el("div", "slot-saved", "该参战槽还没有角色个体。请先到「我的角色队伍」建立并保存角色，再回来安排站位。"));
    return card;
  }
  const role = (prep.roles ?? []).find((item) => item.id === slot.roleId) ?? null;
  const selectedCell = formationEditing[slot.slotIndex] ?? (slot.cell == null ? "" : Number(slot.cell));
  const otherByCell = new Map((view.draftSlots ?? [])
    .filter(other => other.slotIndex !== slot.slotIndex && other.roleId && other.cell != null)
    .map(other => [Number(other.cell), other]));
  const options = [{ value: "", label: slot.cell == null ? "选择一个空战场位置" : "选择战场位置" }];
  for (let offset = 1; offset <= view.cellsPerSide; offset++) {
    const cell = seatNumber * view.cellsPerSide + offset;
    const other = otherByCell.get(cell);
    options.push({
      value: cell,
      label: cell === Number(slot.cell)
        ? `位置 ${cell} · 当前站位`
        : other
          ? `位置 ${cell} · 与${other.roleName ?? other.roleId}交换`
          : `位置 ${cell} · 空位`,
      disabled: slot.cell == null && !!other,
    });
  }
  card.appendChild(el("div", "slot-saved", `${slot.roleName ?? slot.roleId} · 角色个体 ${slot.roleInstanceId ?? "—"}`));
  card.appendChild(prepSelect("安排到战场位置", selectedCell, options, value => {
    formationEditing[slot.slotIndex] = Number(value);
    render();
  }, true));
  card.appendChild(el("div", "prep-tab-hint formation-position-value", `当前权威站位：${slot.cell ?? "未分配"} · 待保存位置：${selectedCell}。`));
  const controls = el("div", "slot-controls");
  const save = button("保存此角色的战场位置", () => submitPreparation({
    operation: "SetPosition",
    revision: view.revision,
    slotIndex: slot.slotIndex,
    cell: selectedCell,
  }), "small");
  save.disabled = busy || selectedCell === "" || Number(selectedCell) === Number(slot.cell);
  controls.appendChild(save);
  card.appendChild(controls);
  return card;
}

function prepWeaponDefinition(prep, id) {
  return (prep.weapons ?? []).find((weapon) => weapon.id === id) ?? null;
}

function prepCategoryText(prep, id) {
  const category = (prep.weaponCategories ?? []).find((item) => item.id === id);
  return category ? `${category.name}（${category.id}）` : String(id ?? "—");
}

function prepRequirementText(prep, requirement) {
  const liquid = typeof requirement.liquid === "number"
    ? (requirement.liquid === 1 ? "Yin" : requirement.liquid === 2 ? "Yang" : "Empty")
    : requirement.liquid;
  const shape = prepShapeId(requirement.shape);
  return `${prepShapeName(prep, shape)}×${requirement.count}（${prepLiquidName(liquid)}）`;
}

function prepSkillLevelsText(definition) {
  const tiers = [...(definition?.powerTiers ?? [])].sort((a, b) => a.level - b.level);
  if (!tiers.length) return "未定义技能等级效果";
  return tiers.map((tier) => {
    const effect = tier.effect === "Heal" ? "治疗" : "伤害";
    const side = tier.targetSide === "Ally" ? "己方" : "敌方";
    return `Lv.${tier.level}（需求合计 ≥ ${tier.minimumTotalJars} Jar）：${effect} ${tier.value} · 射程 ${tier.range} · 目标 ${tier.targetMode}/${tier.maxTargets} · ${side}${tier.allowSelf ? " · 可对自己" : ""}`;
  }).join("；");
}

function buildCharacterProfile(prep, profile) {
  const { role, characterInstanceId, name, loadout } = profile;
  if (!role) return el("div", "loadout-empty", "未选择角色模板，无法展示角色档案。");
  const inventory = prep.view?.skillInventory ?? [];
  const box = el("div", "character-profile");

  const identity = el("section", "loadout-item");
  identity.appendChild(el("strong", "", `角色档案 · ${name || role.name}`));
  identity.appendChild(el("div", "loadout-sub", `角色个体：${characterInstanceId || "未创建/未选择"} · 角色模板：${role.id} · ${role.name}`));
  identity.appendChild(el("div", "loadout-sub", `角色介绍（Persona）：${role.persona || "—"}`));
  identity.appendChild(el("div", "loadout-sub", `可用武器类别：${(role.weaponCategories ?? []).map((id) => prepCategoryText(prep, id)).join("、") || "无"}`));
  identity.appendChild(el("div", "loadout-sub", `基础属性：生命上限 ${role.maxHp} · 基础节拍 ${role.baseTick} · 角色技能槽容量 ${role.skillSlotCapacity ?? 0}`));
  box.appendChild(identity);

  const world = role.world ?? {};
  const resource = el("section", "loadout-item");
  resource.appendChild(el("strong", "", "内部资源系统（独特领域）"));
  resource.appendChild(el("div", "loadout-sub", `领域内容：形状 ${prepShapeName(prep, world.shape)} · 液性 ${prepLiquidName(role.liquid ?? world.liquid)} · 资源区初始容量 ${world.resourceZoneInitialCapacity ?? "—"}`));
  resource.appendChild(el("div", "loadout-sub", `独特领域说明：该角色的资源域由「${prepShapeName(prep, world.shape)} + ${prepLiquidName(role.liquid ?? world.liquid)}」形状/液性组合与下列生产器、工作台参数共同定义。`));
  const producerEntries = (loadout?.producers?.length
    ? loadout.producers.map((item) => ({ enabled: item.enabled !== false, def: item.definition ?? item }))
    : (role.defaults?.producerIds ?? [world.producer?.definitionId]).map((id) => ({
        enabled: true,
        def: (prep.producers ?? []).find((item) => item.definitionId === id) ?? (world.producer?.definitionId === id ? world.producer : null),
      }))).filter((item) => item.def);
  resource.appendChild(el("div", "loadout-sub", `生产器（${producerEntries.length}）：`));
  if (!producerEntries.length) resource.appendChild(el("div", "loadout-empty", "未配置生产器。"));
  for (const entry of producerEntries) {
    const p = entry.def;
    const product = p.outputKind === "EmptyJar" ? `空罐 ${p.shape ? prepShapeName(prep, p.shape) : "?"}` : p.outputKind === "Liquid" ? `散装液 ${prepLiquidName(role.liquid ?? p.liquid)}` : `预装罐 ${p.shape ? prepShapeName(prep, p.shape) : "?"}·${prepLiquidName(p.liquid)}`;
    resource.appendChild(el("div", "loadout-sub", `· ${p.definitionId} · ${entry.enabled ? "启用" : "停用"} · 周期 ${p.intervalTicks} tick · 每周期 ${p.amountPerCycle} · 缓冲 ${p.bufferCapacity} · 产出 ${product}`));
  }
  const benchEntries = (loadout?.workbenches?.length
    ? loadout.workbenches.map((item) => ({ enabled: item.enabled !== false, def: item.definition ?? item }))
    : [(prep.workbenches ?? []).find((item) => item.definitionId === role.defaults?.workbenchId) ?? world.workbench]).filter((item) => item.def);
  resource.appendChild(el("div", "loadout-sub", `工作台（${benchEntries.length}）：`));
  if (!benchEntries.length) resource.appendChild(el("div", "loadout-empty", "未配置工作台。"));
  for (const entry of benchEntries) {
    const w = entry.def;
    resource.appendChild(el("div", "loadout-sub", `· ${w.definitionId} · ${entry.enabled ? "启用" : "停用"} · 槽位 ${w.slot === "Secondary" || w.slot === 1 ? "副" : "主"} · 罐容量 ${w.jarCapacity} · 液容量 ${w.liquidCapacity} · 主形状 [${(w.mainShapes ?? []).map((x) => prepShapeName(prep, x)).join("、")}] · 额外形状 [${(w.extraShapes ?? []).map((x) => prepShapeName(prep, x)).join("、") || "无"}] · 可接受液 [${(w.acceptedLiquids ?? []).map((x) => prepLiquidName(x)).join("、")}] · 存液 ${prepLiquidName(w.storedLiquidType ?? role.liquid)} ${w.storedLiquidCount ?? 0}`));
  }
  box.appendChild(resource);

  const weapons = el("section", "loadout-item");
  weapons.appendChild(el("strong", "", "已装备武器"));
  const weaponEntries = [
    { title: "当前武器", id: loadout?.currentWeaponId || role.defaults?.currentWeaponId, instanceId: loadout?.currentWeaponInstanceId || "保存后生成/未保存", skillIds: loadout?.currentWeaponSkillInstanceIds ?? [] },
    { title: "备用武器（保留，切换后可用）", id: loadout?.reserveWeaponId || role.defaults?.reserveWeaponId, instanceId: loadout?.reserveWeaponInstanceId || "保存后生成/未保存", skillIds: loadout?.reserveWeaponSkillInstanceIds ?? [] },
  ];
  for (const entry of weaponEntries) {
    const weapon = prepWeaponDefinition(prep, entry.id);
    if (!weapon) {
      weapons.appendChild(el("div", "loadout-empty", `${entry.title}：未装备`));
      continue;
    }
    weapons.appendChild(el("div", "loadout-sub", `${entry.title}：${weapon.name}（${weapon.id}） · 武器个体 ${entry.instanceId}`));
    weapons.appendChild(el("div", "loadout-sub", `  属性：类别 ${prepCategoryText(prep, weapon.category)} · 伤害 ${weapon.damagePerHit}×${weapon.hitCount} · 射程 ${weapon.range} · 目标模式 ${weapon.targetMode} · 节拍修正 ${weapon.tickModifier >= 0 ? "+" : ""}${weapon.tickModifier} · 重量 ${weapon.weight} · 技能槽容量 ${weapon.skillSlotCapacity ?? 0}`));
    weapons.appendChild(el("div", "loadout-sub", `  已安装武器技能：${entry.skillIds.length ? entry.skillIds.join("、") : "无（空槽）"}`));
  }
  box.appendChild(weapons);

  const skills = el("section", "loadout-item");
  skills.appendChild(el("strong", "", "技能槽与订单配置"));
  const groups = [
    { label: "角色技能槽", kind: "Character", capacity: role.skillSlotCapacity ?? 0, ids: loadout?.characterSkillInstanceIds ?? [] },
    { label: "当前武器技能槽", kind: "Weapon", capacity: prepWeaponDefinition(prep, loadout?.currentWeaponId || role.defaults?.currentWeaponId)?.skillSlotCapacity ?? 0, ids: loadout?.currentWeaponSkillInstanceIds ?? [] },
    { label: "备用武器技能槽", kind: "Weapon", capacity: prepWeaponDefinition(prep, loadout?.reserveWeaponId || role.defaults?.reserveWeaponId)?.skillSlotCapacity ?? 0, ids: loadout?.reserveWeaponSkillInstanceIds ?? [] },
  ];
  const shown = new Set();
  for (const group of groups) {
    skills.appendChild(el("div", "loadout-sub", `${group.label}（${group.ids.length}/${group.capacity}）：${group.ids.length ? "" : "空槽"}`));
    for (const id of group.ids) {
      const instance = inventory.find((item) => item.instanceId === id);
      if (!instance) {
        skills.appendChild(el("div", "loadout-empty", `· ${id}（未在当前技能库存中找到）`));
        continue;
      }
      if (shown.has(id)) continue;
      shown.add(id);
      const definition = instance.definition ?? (prep.skills ?? []).find((item) => item.id === instance.definitionId);
      skills.appendChild(el("div", "loadout-sub", `· ${instance.name}（${instance.kind === "Character" ? "角色技能" : "武器技能"}） · 实例 ${instance.instanceId} · 模板 ${instance.definitionId}`));
      skills.appendChild(el("div", "loadout-sub", `  等级效果：${prepSkillLevelsText(definition)}`));
      const orders = instance.orders ?? [];
      if (!orders.length) skills.appendChild(el("div", "loadout-empty", "  订单槽：空（未配置订单，不触发技能）"));
      else for (const order of orders) {
        const orderText = `${order.id}${order.enabled === false ? "（已停用）" : ""} · 需求 [${(order.requirements ?? []).map((req) => prepRequirementText(prep, req)).join("，")}] · 合计 ${order.totalJars} Jar · ${order.resolvedLevel > 0 ? `触发 Lv.${order.resolvedLevel}` : "未达 Lv.1 门槛"}`;
        skills.appendChild(el("div", "loadout-sub", `  订单槽：${orderText}`));
      }
    }
  }
  const installedIds = new Set(groups.flatMap((group) => group.ids));
  const uninstalled = inventory.filter((item) => !installedIds.has(item.instanceId));
  skills.appendChild(el("div", "loadout-sub", `未安装技能个体 ${uninstalled.length} 个${uninstalled.length ? "：" + uninstalled.map((item) => `${item.name}（${item.instanceId}）`).join("、") : ""}`));
  box.appendChild(skills);
  return box;
}

function buildCharacterCollectionPanel(prep) {
  const panel = el("section", "character-collection-panel");
  const heading = el("div", "prep-workbench-description",
    "每位玩家拥有并自由配置自己的角色队伍。角色个体跨对局保留；创建个体时选择角色模板，武器个体、技能槽、资源系统与订单配置在参战整备保存后写回该个体。匹配事件触发两名玩家遭遇后，再从各自队伍安排上场角色与战场位置。同场阵容内角色模板不可重复。");
  panel.appendChild(heading);

  const createCard = el("div", "character-create-card");
  createCard.appendChild(el("h3", "", "创建新的角色个体"));
  const fields = el("div", "character-create-fields");
  const roleSelect = document.createElement("select");
  for (const role of prep.roles ?? []) {
    const option = document.createElement("option");
    option.value = role.id;
    option.textContent = `${role.name} · ${prepLiquidName(role.liquid)} / ${prepShapeName(prep, role.world?.shape)}`;
    roleSelect.appendChild(option);
  }
  const nameInput = document.createElement("input");
  nameInput.type = "text";
  nameInput.maxLength = 48;
  nameInput.placeholder = "个体名称（可留空，使用模板名称）";
  fields.appendChild(roleSelect);
  fields.appendChild(nameInput);
  createCard.appendChild(fields);
  createCard.appendChild(button("创建并加入我的角色队伍", async () => {
    if (busy || !roleSelect.value) return;
    try {
      busy = true;
      state = await requestJson(API.createCharacter, { roleId: roleSelect.value, name: nameInput.value.trim() || null });
      prepNotice = "新的角色个体已保存到当前玩家的持久角色库。";
    } catch (error) {
      prepNotice = "创建角色个体失败：" + error.message;
    } finally {
      busy = false;
      render();
    }
  }, "order"));
  panel.appendChild(createCard);

  const collection = state.characterCollection;
  const characters = collection?.characters ?? [];
  const list = el("div", "character-collection-list");
  list.appendChild(el("h3", "", `${sideName(collection?.owner)} · 已拥有 ${characters.length} 个角色个体`));
  if (!characters.length) {
    list.appendChild(el("div", "loadout-empty", "当前玩家的角色库为空。请先创建一个角色个体。"));
  }
  for (const character of characters) {
    const card = el("article", "character-owned-card");
    const title = el("div", "character-owned-title");
    title.appendChild(el("strong", "", character.name));
    title.appendChild(el("span", "mono muted", character.characterInstanceId));
    card.appendChild(title);
    card.appendChild(el("div", "loadout-sub", `角色模板：${character.roleName}（${character.roleId}）`));
    if (character.loadout) {
      card.appendChild(el("div", "role-skill-hint", `已保存整备 · 当前武器 ${character.loadout.currentWeaponId} · 备用武器 ${character.loadout.reserveWeaponId}`));
    } else {
      card.appendChild(el("div", "loadout-sub", "尚无保存的个体整备；加入本场队伍并首次保存整备后写入该个体。"));
    }
    const role = (prep.roles ?? []).find((item) => item.id === character.roleId);
    if (role) {
      const details = el("details", "character-profile-details");
      details.appendChild(el("summary", "", "角色档案：全部属性 · 内部资源系统 · 已装备武器 · 技能与订单配置"));
      details.appendChild(buildCharacterProfile(prep, {
        role,
        characterInstanceId: character.characterInstanceId,
        name: character.name,
        loadout: character.loadout,
      }));
      card.appendChild(details);
    }
    list.appendChild(card);
  }
  panel.appendChild(list);
  return panel;
}

function renderPreparation() {
  const root = $("prepRoot");
  root.replaceChildren();
  showPrepSurface(state.seed);
  const prep = state.preparation;
  const view = prep?.view;
  if (!view) {
    root.appendChild(el("div", "prep-notice", "准备状态缺失，无法继续。"));
    return;
  }
  const stage = view.stage;
  const preparing = stage === "PreparingPlayer0" || stage === "PreparingPlayer1";
  const seatNumber = stage === "PreparingPlayer0" ? 0 : stage === "PreparingPlayer1" ? 1 : null;
  const seat = seatNumber === 0 ? "Player0" : seatNumber === 1 ? "Player1" : null;
  const cellsPerSide = view.cellsPerSide ?? 3;
  const maxUnits = view.maxUnitsPerSide;

  const head = el("div", "prep-head");
  const heading = el("div");
  heading.appendChild(el("h2", "", preparing ? `${seatDisplayName(seat)} · 编成与整备` : "双方阵容已翻开"));
  heading.appendChild(el(
    "div", "prep-sub",
    preparing
      ? `匹配遭遇后，从己方角色队伍安排 1..${maxUnits} 名角色上场；每名角色拥有独立资源领域。为技能实例配置订单、把技能实例放入角色/武器技能槽、把武器个体赋予角色，再锁定上场。`
      : "双方均已锁定并公开阵容。备用武器、技能配置与私有编成不再显示；整备已冻结并编译进真实战斗。"
  ));
  head.appendChild(heading);
  const pills = el("div", "prep-pills");
  pills.appendChild(el("span", "prep-pill " + (view.player0Locked ? "on p0" : "p0"), `玩家一：${view.player0Locked ? "已锁定" : "未锁定"}`));
  pills.appendChild(el("span", "prep-pill " + (view.player1Locked ? "on p1" : "p1"), `玩家二：${view.player1Locked ? "已锁定" : "未锁定"}`));
  pills.appendChild(el("span", "prep-pill", `修订 ${view.revision}`));
  head.appendChild(pills);
  root.appendChild(head);
  if (prepNotice) root.appendChild(el("div", "prep-notice", prepNotice));

  if (preparing) {
    const slots = [...(view.draftSlots ?? [])].sort((a, b) => a.slotIndex - b.slotIndex);
    ensurePrepEditing(slots, seatNumber, prep, cellsPerSide);
    const savedSlots = slots.filter((slot) => !!slot.roleId);
    const count = savedSlots.length;
    const banner = el("div", "prep-banner prep-roster-bar");
    banner.appendChild(el("span", "", seatNumber === 0
      ? `玩家一先手：锁定后立即隐藏私有阵容并要求把设备交给玩家二。容量 ${cellsPerSide} 格，当前上场 ${count} / ${maxUnits}。`
      : `玩家二独立编成，玩家一的角色、武器、整备与备用不会出现在本屏。当前上场 ${count} / ${maxUnits}。`));
    const countControls = el("div", "slot-controls");
    const minus = button("− 减少一人", () => {
      if (savedSlots.length <= 1) { prepNotice = "每方至少上场 1 人。"; render(); return; }
      const last = [...savedSlots].sort((a, b) => a.slotIndex - b.slotIndex).at(-1);
      delete prepEditing[last.slotIndex];
      submitPreparation({ operation: "ClearSlot", revision: view.revision, slotIndex: last.slotIndex });
    }, "secondary small");
    minus.disabled = count <= 1 || busy;
    const plus = button("＋ 增加一人", () => {
      if (count >= maxUnits) { prepNotice = "已达到本局容量上限。"; render(); return; }
      const target = slots.find((slot) => !slot.roleId && prepEditing[slot.slotIndex]);
      prepNotice = target ? `请填写槽位 ${target.slotIndex + 1}：选择角色并保存即可增加一人。` : "请填写下一个空槽位后保存。";
      render();
      if (target) $("prepRoot").querySelector(`.roster-slot:nth-child(${target.slotIndex + 1})`)?.scrollIntoView({ behavior: "smooth", block: "start" });
    }, "secondary small");
    plus.disabled = count >= maxUnits || busy;
    countControls.appendChild(minus);
    countControls.appendChild(plus);
    banner.appendChild(countControls);
    root.appendChild(banner);
    const tabs = [
      { id: "characters", label: "我的角色队伍", note: "管理当前玩家拥有并自由配置的角色队伍。角色模板只是共享定义，每个角色个体都有独立 ID、持久整备和完整角色档案；同一方上场阵容内角色模板不可重复。" },
      { id: "roster", label: "本场上场安排", note: "遭遇匹配后，从自己的角色队伍选择本场出场角色；同一方阵容内角色模板不可重复。这里不安排战场位置。" },
      { id: "formation", label: "战场布阵", note: "从已保存的参战角色中，分别指定己方战场位置。位置是独立战场实体，不属于角色个体；每个位置只能被一个角色占用。" },
      { id: "weapons", label: "武器配置", note: "将武器个体赋予角色的当前/备用武器槽；武器允许重复使用同一模板（需不同个体）。战斗中当前武器决定可用武器技能。" },
      { id: "resources", label: "资源系统", note: "配置生产器与工作台实例、产量、容量和形状规则。" },
      { id: "skills", label: "技能与订单", note: "为技能实例手动配置订单需求（形状/液性/数量），再把技能实例放进角色或武器技能槽；取走即从原槽位移除。订单交付时按总 Jar 数达到的最高门槛触发 Lv.1/2/3 效果。" },
    ];
    const nav = el("nav", "prep-workbench-nav");
    nav.setAttribute("aria-label", "编成与整备工作区");
    for (const tab of tabs) {
      const control = button(tab.label, () => { prepActiveTab = tab.id; render(); },
        "prep-workbench-tab" + (prepActiveTab === tab.id ? " active" : ""));
      control.setAttribute("aria-current", prepActiveTab === tab.id ? "page" : "false");
      nav.appendChild(control);
    }
    root.appendChild(nav);
    const activeDescription = tabs.find((tab) => tab.id === prepActiveTab) ?? tabs[0];
    root.appendChild(el("div", "prep-workbench-description", activeDescription.note));
    if (prepActiveTab === "characters") {
      root.appendChild(buildCharacterCollectionPanel(prep));
    } else {
      const grid = el("div", "prep-grid");
      for (const slot of slots) {
        grid.appendChild(prepActiveTab === "formation"
          ? buildFormationSlot(slot, seatNumber, prep, view)
          : buildDraftSlot(slot, seatNumber, prep, view, prepActiveTab));
      }
      root.appendChild(grid);
    }

    const actions = el("div", "prep-actions");
    const unplacedCount = savedSlots.filter(slot => slot.cell == null).length;
    const lock = button(
      seatNumber === 0 ? "锁定玩家一阵容，交给玩家二" : "锁定玩家二阵容，翻开双方阵容",
      () => submitPreparation({ operation: "Lock", revision: view.revision }), "order"
    );
    lock.disabled = count < 1 || count > maxUnits || unplacedCount > 0;
    actions.appendChild(lock);
    actions.appendChild(el("p", "hint", count < 1
      ? "请至少保存一名角色；空槽位可以不使用。"
      : unplacedCount > 0
        ? `已保存 ${count} 名角色；还有 ${unplacedCount} 名角色未安排战场位置。请先打开「战场布阵」并为每名角色选择一个空位。`
        : `已保存 ${count} 名角色，且全部完成站位；锁定后角色整备与战场布阵一并冻结。双方锁定前不会开始战斗。`));
    root.appendChild(actions);
    return;
  }

  if (stage === "Revealed") {
    const revealed = view.revealedSlots ?? [];
    root.appendChild(el("div", "prep-banner warm", `请把设备交回玩家一。确认后 Authority 将一次性编译双方 ${revealed.length} 名真实单位与独立角色域（含已配置生产器、工作台、订单技能），再经普通意图开始战斗。`));
    for (const side of ["Player0", "Player1"]) {
      root.appendChild(el("h3", "reveal-seat-title " + (side === "Player0" ? "p0" : "p1"), `${seatDisplayName(side)} · 公开阵容`));
      const grid = el("div", "prep-grid");
      const list = revealed.filter((slot) => slot.seat === side).sort((a, b) => a.slotIndex - b.slotIndex);
      for (const slot of list) {
        const card = el("div", "reveal-card");
        card.appendChild(el("h4", "", slot.roleName ?? slot.roleId));
        card.appendChild(el("div", "", `槽位 ${slot.slotIndex + 1} · 单位 #${slot.unitId}`));
        card.appendChild(el("div", "", `格位 ${slot.cell}`));
        const weapon = el("div");
        weapon.appendChild(document.createTextNode("当前武器："));
        weapon.appendChild(el("strong", "", slot.currentWeaponName ?? slot.currentWeaponId));
        card.appendChild(weapon);
        card.appendChild(el("div", "role-skill-hint", "订单技能、生产器与工作台配置已随本次编译冻结为真实模块；数值与身份见之后战场/己方域。"));
        grid.appendChild(card);
      }
      root.appendChild(grid);
    }
    const actions = el("div", "prep-actions");
    const start = button("玩家一已确认 · 开始真实战斗", () => submitPreparation({ operation: "BeginBattle", revision: view.revision }), "order");
    start.disabled = !view.canStartBattle;
    actions.appendChild(start);
    actions.appendChild(el("p", "hint", "开战后编成与整备均不可再改；战斗中持续换台/战中编辑不属于本版本。"));
    root.appendChild(actions);
    return;
  }
  root.appendChild(el("div", "prep-notice", `未识别的准备阶段：${stage}`));
}


const EVENT_TONES = {
  ActionStepExecuted: "action",
  ActionSkipped: "skip",
  DamageDealt: "damage",
  Healed: "heal",
  UnitDied: "death",
  WeaponSwitched: "weapon",
  WeaponConsumed: "weapon",
  OrderActionResolved: "order",
  OrderStageReached: "order-stage",
  AssemblyChanged: "private",
  TickAdvanced: "tick",
  GameEnded: "end",
};

function focusEventRow(sequence) {
  const row = document.getElementById("event-" + sequence);
  if (!row) {
    setNotice(`起因事件 #${sequence} 不在当前显示窗口内（列表仅显示最近事件）。`);
    return;
  }
  row.scrollIntoView({ behavior: "smooth", block: "center" });
  row.classList.remove("flash");
  void row.offsetWidth;
  row.classList.add("flash");
  setTimeout(() => row.classList.remove("flash"), 1600);
}

function renderEvents() {
  const root = $("events");
  root.replaceChildren();
  const all = [...(state.events ?? [])].reverse();
  const events = all.slice(0, 160);
  const heading = $("eventsHeading");
  if (heading) {
    const viewerLabel = state.hotSeat ? sideName(state.activeSeat) : "你";
    heading.textContent = `事件流（${viewerLabel}的视角 · ${all.length} 条）`;
  }
  if (!events.length) {
    root.appendChild(el("div", "muted", "尚无事件。"));
    return;
  }
  for (const event of events) {
    const tone = EVENT_TONES[event.kind];
    const row = el("div", "event" + (tone ? " " + tone : ""));
    row.id = `event-${event.sequence}`;
    row.appendChild(el("span", "seq", `#${event.sequence}`));
    row.appendChild(el("span", "kind", EVENT_LABELS[event.kind] ?? event.kind));
    const detail = el("span", "detail");
    detail.appendChild(document.createTextNode(formatEvent(event)));
    if (event.causeSequence != null) {
      const link = el("button", "cause-link", `定位 #${event.causeSequence}`);
      link.type = "button";
      link.title = "跳到同一事件流中的起因事件";
      link.addEventListener("click", () => focusEventRow(event.causeSequence));
      detail.appendChild(link);
    }
    row.appendChild(detail);
    root.appendChild(row);
  }
  if (all.length > events.length) {
    root.appendChild(el("div", "muted", `仅显示最近 ${events.length} 条，较早事件请导出只读回放查看。`));
  }
}

function renderBattleHandoff() {
  const root = $("prepRoot");
  root.replaceChildren();
  $("battleRoot").classList.add("hidden");
  showPrepSurface(state.seed);
  $("replayBtn").disabled = true;
  $("exportReplayBtn").disabled = true;
  const view = state.view;
  const nextSeat = state.pendingSeat;
  const wrap = el("div", "handoff");
  const card = el("div", "handoff-card");
  card.appendChild(
    el("span", "seat-badge", `轮到${seatDisplayName(nextSeat)}行动 · 上一席私有信息已隐藏`)
  );
  card.appendChild(el("h2", "", `请把设备交给${seatDisplayName(nextSeat)}`));
  card.appendChild(
    el(
      "p",
      "",
      "交接期间服务端只返回公开观众视图：上一席的角色域、订单、生产器、手牌、草稿与私有事件流都不在响应中；公开战场如下。"
    )
  );
  const board = el("div", "handoff-board");
  board.appendChild(
    el(
      "div",
      "handoff-line",
      `状态 ${STATUS_LABELS[view.status] ?? view.status} · 回合 ${view.battle.round} · tick ${view.battle.worldTick} · 阶段 ${view.battle.phase} · 结果 ${OUTCOME_LABELS[view.battle.outcome] ?? view.battle.outcome}`
    )
  );
  for (const unit of [...view.battle.units].sort((a, b) => a.unitId - b.unitId)) {
    const pending = view.battle.pendingUnitId === unit.unitId;
    board.appendChild(
      el(
        "div",
        "handoff-unit" + (unit.side === "Player0" ? " p0" : " p1") + (unit.dead ? " dead" : "") + (pending ? " pending" : ""),
        `${sideName(unit.side)} · 单位 #${unit.unitId} ${unit.roleName ?? ""} · 格 ${unit.cell} · HP ${unit.hp}/${unit.maxHp} · 进度 ${unit.progress}/${unit.tickTarget} · 当前武器 ${unit.currentWeaponId ?? "无"}${unit.hasHiddenReserve ? " · 备用未揭示" : ""}${unit.dead ? " · 已倒下" : ""}${pending ? " · 待行动" : ""}`
      )
    );
  }
  card.appendChild(board);
  card.appendChild(button(`我是${seatDisplayName(nextSeat)}，接手行动`, handoffSeat));
  wrap.appendChild(card);
  root.appendChild(wrap);
}

function renderBattleWorkspace() {
  const nav = $("battleWorkspaceNav");
  const main = $("battleMainCol");
  const side = $("battleSideCol");
  if (!nav || !main || !side) return;
  const layouts = {
    battle: { main: ["battlePanel", "resultPanel", "sessionPanel"], side: ["telemetryPanel", "timelinePanel"] },
    domain: { main: ["domainPanel"], side: [] },
    telemetry: { main: [], side: ["telemetryPanel"] },
    events: { main: [], side: ["timelinePanel"] },
    replay: { main: ["sessionPanel"], side: [] },
  };
  const layout = layouts[battleActiveTab] ?? layouts.battle;
  const visible = new Set([...layout.main, ...layout.side]);
  for (const id of ["battlePanel", "domainPanel", "resultPanel", "sessionPanel", "telemetryPanel", "timelinePanel"]) {
    const panel = $(id);
    if (panel) panel.classList.toggle("workspace-panel-hidden", !visible.has(id));
  }
  main.classList.toggle("workspace-column-hidden", layout.main.length === 0);
  side.classList.toggle("workspace-column-hidden", layout.side.length === 0);
  $("battleRoot").classList.toggle("workspace-single-column", layout.main.length === 0 || layout.side.length === 0);
  for (const control of nav.querySelectorAll("[data-battle-tab]")) {
    const active = control.dataset.battleTab === battleActiveTab;
    control.classList.toggle("active", active);
    control.setAttribute("aria-current", active ? "page" : "false");
  }
}

function render() {
  if (!state) {
    renderHandoff();
    return;
  }
  lastSeed = state.seed ?? lastSeed;
  if (state.preparation) {
    renderPreparation();
    return;
  }
  if (state.hotSeat && state.view?.status === "Active" && state.pendingSeat && state.pendingSeat !== state.activeSeat) {
    renderBattleHandoff();
    return;
  }
  $("prepRoot").classList.add("hidden");
  $("battleRoot").classList.remove("hidden");
  renderHeader();
  renderBanner();
  renderUnits();
  renderDomain();
  renderActions();
  renderDraft();
  renderEvents();
  renderBattleWorkspace();
}

function appendReplayView(root, view, title) {
  const section = el("section", "replay-section");
  section.appendChild(el("h3", "", title));
  const battle = view.battle;
  section.appendChild(
    el(
      "div",
      "replay-summary",
      `状态 ${STATUS_LABELS[view.status] ?? view.status} · 回合 ${battle.round} · tick ${battle.worldTick} · 阶段 ${battle.phase} · 结果 ${OUTCOME_LABELS[battle.outcome] ?? battle.outcome ?? "-"}`
    )
  );
  const units = el("div", "replay-units");
  for (const unit of battle.units) {
    const side = sideName(unit.side);
    const weapon = unit.currentWeaponId ?? "无";
    const revealed = unit.revealedWeaponIds?.length ? ` · 已揭示 [${unit.revealedWeaponIds.join(", ")}]` : "";
    units.appendChild(
      el("div", "detail-line", `${side} · 单位 #${unit.unitId} · 角色 ${unit.roleName ?? unit.roleId ?? "-"} · 格 ${unit.cell} · HP ${unit.hp}/${unit.maxHp} · 进度 ${unit.progress}/${unit.tickTarget ?? "?"} · 武器 ${weapon}${unit.hasHiddenReserve ? " · 备用未揭示" : ""}${revealed}${unit.dead ? " · 已倒下" : ""}`)
    );
  }
  section.appendChild(units);
  for (const own of view.ownUnits ?? []) {
    const domainView = el("div", "domain replay-domain");
    appendDomain(domainView, view, own);
    section.appendChild(domainView);
  }
  root.appendChild(section);
}

function renderReplayDialog() {
  const body = $("replayBody");
  const meta = $("replayMeta");
  body.replaceChildren();
  if (!replayDocument) return;
  const replay = replayDocument.replay;
  meta.textContent = `只读 · 格式 ${replayDocument.format} · API ${replayDocument.apiVersion} · 内容 ${replayDocument.contentVersion} · 视角 ${replay.viewer}`;
  const warning = el("div", "replay-warning", "以下为导出瞬间的静态快照，不会随实时对局更新；只有初始配置回放与当前终局投影，不提供导入或继续行动。");
  body.appendChild(warning);
  appendReplayView(body, replay.initialView, "初始配置（开战前；含己方私有资源世界）");
  const finalWrap = el("section", "replay-section");
  finalWrap.appendChild(el("h3", "", "当前终局投影"));
  const finalView = replay.finalView;
  finalWrap.appendChild(
    el(
      "div",
      "replay-summary",
      `状态 ${STATUS_LABELS[finalView.status] ?? finalView.status} · 回合 ${finalView.battle.round} · tick ${finalView.battle.worldTick} · 阶段 ${finalView.battle.phase} · 结果 ${OUTCOME_LABELS[finalView.battle.outcome] ?? finalView.battle.outcome ?? "-"}`
    )
  );
  for (const own of finalView.ownUnits ?? []) {
    const domainView = el("div", "domain replay-domain");
    appendDomain(domainView, finalView, own);
    finalWrap.appendChild(domainView);
  }
  body.appendChild(finalWrap);
  const eventSection = el("section", "replay-section");
  eventSection.appendChild(el("h3", "", `完整可见事件（${replay.events.length}）`));
  for (const event of replay.events) {
    const row = el("div", "event");
    row.appendChild(el("span", "seq", `#${event.sequence}`));
    row.appendChild(el("span", "kind", EVENT_LABELS[event.kind] ?? event.kind));
    row.appendChild(el("span", "detail", formatEvent(event)));
    eventSection.appendChild(row);
  }
  body.appendChild(eventSection);
}

async function openReplayDialog() {
  if (!state?.view || state.view.status === "Setup") return;
  try {
    replayDocument = await fetchReadOnlyReplay();
    renderReplayDialog();
    const dialog = $("replayDialog");
    if (!dialog.open) dialog.showModal();
  } catch (error) {
    showNoticeForCurrentSurface("读取回放失败：" + error.message);
  }
}

async function newGame() {
  if (busy) return;
  const raw = $("seedInput").value.trim();
  let seed = null;
  if (raw !== "") {
    const parsed = Number(raw);
    if (!Number.isSafeInteger(parsed) || parsed < 0) {
      showNoticeForCurrentSurface("种子必须是非负整数。");
      return;
    }
    seed = parsed;
  }
  busy = true;
  try {
    state = await requestJson(API.newGame, { seed });
    lastSeed = state.seed ?? null;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    orderTargets = {};
    skillTargets = {};
    replayDocument = null;
    if ($("replayDialog").open) $("replayDialog").close();
    prepNotice = "";
    setNotice("");
    render();
  } catch (error) {
    showNoticeForCurrentSurface("新对局失败：" + error.message);
  } finally {
    busy = false;
  }
}

/* =====================================================================
 * Old-prototype style battle shell, two-lock composer and session/replay.
 * Late function declarations intentionally supersede earlier draft/page
 * versions: the preparation block above is kept verbatim, while battle
 * presentation and interaction follow the frozen prototype's layout.
 * ===================================================================== */

let battleUi = {
  turnKey: null,
  pendingId: null,
  composer: { order: "PrepFirst", prep: null, combat: null },
  history: [],
  baseContext: { candidates: [], view: null },
  afterFirstContext: null,
  error: null,
  syncing: false,
  syncingToken: 0,
  submitting: false,
  ticking: false,
  autoTick: true,
  tickSpeed: 520,
  timer: null,
  cellsPerSide: 3,
};

const contentCatalog = {
  weapons: new Map(),
  skills: new Map(),
  roles: new Map(),
};

function htmlEscape(value) {
  return String(value ?? "").replace(/[&<>"']/g, (ch) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
  }[ch]));
}

function rememberCatalog(prep) {
  if (!prep) return;
  for (const weapon of prep.weapons ?? []) contentCatalog.weapons.set(weapon.id, weapon);
  for (const skill of prep.skills ?? []) contentCatalog.skills.set(skill.id, skill);
  for (const role of prep.roles ?? []) contentCatalog.roles.set(role.id, role);
  if (prep.view?.cellsPerSide) battleUi.cellsPerSide = prep.view.cellsPerSide;
}

function rememberMetaCatalog(catalog) {
  if (!catalog) return;
  for (const weapon of catalog.weapons ?? []) contentCatalog.weapons.set(weapon.id, weapon);
  for (const skill of catalog.skills ?? []) contentCatalog.skills.set(skill.id, skill);
  for (const role of catalog.roles ?? []) contentCatalog.roles.set(role.id, role);
}

function weaponName(id) {
  if (!id) return "徒手";
  return contentCatalog.weapons.get(id)?.name ?? id;
}

function skillDisplayName(id) {
  if (!id) return "";
  return contentCatalog.skills.get(id)?.name ?? id;
}

function roleDisplayName(roleId, roleName) {
  return roleName ?? contentCatalog.roles.get(roleId)?.name ?? roleId ?? "单位";
}

function sideLabel(side) {
  return side === "Player0" ? "玩家一" : side === "Player1" ? "玩家二" : String(side ?? "");
}

function unitLabelFor(unitId, view = state?.view) {
  if (unitId == null) return "—";
  const unit = (view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  if (!unit) return `单位 #${unitId}`;
  return `${roleDisplayName(unit.roleId, unit.roleName)}（#${unitId}）`;
}

function isAwaitingHandoff() {
  return Boolean(
    state?.hotSeat
    && state.view?.status === "Active"
    && state.pendingSeat
    && state.pendingSeat !== state.activeSeat
  );
}

function cancelAutoTick() {
  if (battleUi.timer != null) {
    clearTimeout(battleUi.timer);
    battleUi.timer = null;
  }
}

function resetComposerState() {
  battleUi.composer = { order: "PrepFirst", prep: null, combat: null };
  battleUi.history = [];
  battleUi.afterFirstContext = null;
  battleUi.error = null;
  battleUi.draftId = null;
  battleUi.syncing = false;
  battleUi.syncingToken++;
}

function resetBattleRuntime() {
  cancelAutoTick();
  battleUi.turnKey = null;
  battleUi.pendingId = null;
  battleUi.baseContext = { candidates: [], view: null };
  battleUi.submitting = false;
  battleUi.ticking = false;
  battleUi.autoTick = true;
  resetComposerState();
}

function syncBattleTurnFromState() {
  const view = state?.view;
  const active = view?.status === "Active";
  const pendingId = view?.battle?.pendingUnitId ?? null;
  const key = `${state?.activeSeat ?? ""}:${view?.viewer ?? ""}:${pendingId ?? ""}`;
  if (!active) {
    if (battleUi.turnKey !== key) {
      battleUi.turnKey = key;
      resetComposerState();
      battleUi.baseContext = { candidates: [], view: null };
    }
    battleUi.pendingId = null;
    return;
  }
  if (battleUi.turnKey === key) {
    if (pendingId == null) battleUi.pendingId = null;
    return;
  }
  battleUi.turnKey = key;
  resetComposerState();
  battleUi.pendingId = pendingId;
  const handoff = isAwaitingHandoff();
  battleUi.baseContext = handoff
    ? { candidates: [], view }
    : { candidates: state.availableActions ?? [], view };
}

function composerPrepStep(prep) {
  if (!prep) return null;
  if (prep.kind === "Switch") return { actionId: "prep.switch" };
  if (prep.kind === "Swap") return { actionId: "prep.swap", targetUnitId: prep.targetUnitId ?? null, targetPositionId: prep.targetPositionId };
  return null;
}

function composerCombatStep(combat) {
  if (!combat) return null;
  if (combat.kind === "Attack") {
    return { actionId: "combat.attack", targetUnitId: combat.targetUnitId ?? null };
  }
  if (combat.kind === "Skill") {
    return {
      actionId: "combat.use_skill",
      targetUnitId: combat.targetUnitId ?? null,
      skillInstanceId: combat.skillInstanceId,
      skillOrderInstanceId: combat.skillOrderInstanceId,
      optionId: combat.optionId,
      optionVersion: combat.optionVersion,
    };
  }
  return null;
}

function buildComposerSteps(composer = battleUi.composer) {
  const prep = composerPrepStep(composer.prep);
  const combat = composerCombatStep(composer.combat);
  const steps = [];
  if (composer.order === "CombatFirst") {
    if (combat) steps.push(combat);
    if (prep) steps.push(prep);
  } else {
    if (prep) steps.push(prep);
    if (combat) steps.push(combat);
  }
  return steps;
}

function pushComposerHistory() {
  battleUi.history.push(JSON.parse(JSON.stringify(battleUi.composer)));
  if (battleUi.history.length > 25) battleUi.history.shift();
}

function baseContext() {
  if (battleUi.baseContext?.view) return battleUi.baseContext;
  return { candidates: state?.availableActions ?? [], view: state?.view ?? null };
}

function prepOptionContext() {
  const composer = battleUi.composer;
  if (composer.order === "CombatFirst" && composer.combat && battleUi.afterFirstContext) {
    return battleUi.afterFirstContext;
  }
  return baseContext();
}

function combatOptionContext() {
  const composer = battleUi.composer;
  if (composer.order === "PrepFirst" && composer.prep && battleUi.afterFirstContext) {
    return battleUi.afterFirstContext;
  }
  return baseContext();
}

function describeComposer(composer = battleUi.composer) {
  const order = composer.order === "CombatFirst" ? "先交战后整备" : "先整备后交战";
  let prepText = "无整备";
  if (composer.prep?.kind === "Switch") prepText = "换武器";
  else if (composer.prep?.kind === "Swap") prepText = composer.prep.targetUnitId != null
    ? `换位→${unitLabelFor(composer.prep.targetUnitId)}`
    : `移动→${composer.prep.targetPositionId}`;
  let combatText = "无交战";
  if (composer.combat?.kind === "Attack") {
    combatText = composer.combat.targetUnitId != null
      ? `攻击→${unitLabelFor(composer.combat.targetUnitId)}`
      : "攻击（自动目标）";
  } else if (composer.combat?.kind === "Skill") {
    combatText = composer.combat.targetUnitId != null
      ? `技能→${unitLabelFor(composer.combat.targetUnitId)}`
      : "技能（自动目标）";
  }
  return `${order}：${prepText}；${combatText}`;
}

function describeComposerStep(step) {
  if (!step) return "";
  if (step.actionId === "prep.switch") return "换武器";
  if (step.actionId === "prep.swap") return step.targetUnitId != null
    ? `换位 → ${unitLabelFor(step.targetUnitId)}`
    : `移动 → ${step.targetPositionId}`;
  if (step.actionId === "combat.attack") {
    return step.targetUnitId != null ? `攻击 → ${unitLabelFor(step.targetUnitId)}` : "攻击（自动目标）";
  }
  if (step.actionId === "combat.use_skill") {
    return `技能实例 ${step.skillInstanceId} · 订单 ${step.skillOrderInstanceId}${step.targetUnitId != null ? ` → ${unitLabelFor(step.targetUnitId)}` : "（自动目标）"}`;
  }
  return String(step.actionId ?? "");
}

function describeComposerError(error) {
  if (!error) return "未知错误";
  if (typeof error === "string") return error;
  const head = [error.code, error.detail].filter(Boolean).join("：");
  const step = Number.isInteger(error.stepIndex) && error.stepIndex >= 0 ? `（步骤 ${error.stepIndex + 1}）` : "";
  return head ? `${head}${step}` : JSON.stringify(error);
}

async function syncComposer() {
  if (!state?.view || state.view.status !== "Active" || state.preparation || isAwaitingHandoff()) return;
  if (battleUi.syncing) return;
  const token = ++battleUi.syncingToken;
  battleUi.syncing = true;
  battleUi.error = null;
  const steps = buildComposerSteps();
  try {
    if (steps.length === 0) {
      if (state.draft && state.draft.depth > 0) {
        const rolled = await requestJson(API.draft, {
          operation: "Rollback",
          draftId: state.draft.draftId,
          depth: 0,
        });
        if (token !== battleUi.syncingToken) return;
        if (rolled?.state) state = rolled.state;
      }
      battleUi.afterFirstContext = null;
      return;
    }
    if (!state.draft?.draftId) {
      const opened = await requestJson(API.draft, { operation: "Open" });
      if (token !== battleUi.syncingToken) return;
      if (!opened?.accepted || !opened.state?.draft?.draftId) {
        battleUi.error = opened?.reject ?? { code: "DraftUnavailable" };
        return;
      }
      state = opened.state;
    }
    const draftId = state.draft.draftId;
    battleUi.draftId = draftId;
    if ((state.draft.depth ?? 0) > 0) {
      const rolled = await requestJson(API.draft, { operation: "Rollback", draftId, depth: 0 });
      if (token !== battleUi.syncingToken) return;
      if (rolled?.state) state = rolled.state;
    }
    battleUi.afterFirstContext = null;
    for (let i = 0; i < steps.length; i++) {
      const result = await requestJson(API.draft, {
        operation: "AppendStep",
        draftId,
        step: steps[i],
      });
      if (token !== battleUi.syncingToken) return;
      if (result?.state) state = result.state;
      if (!result?.accepted) {
        battleUi.error = result?.actionReject ?? result?.reject ?? { code: "Rejected" };
        return;
      }
      if (i === 0) {
        battleUi.afterFirstContext = {
          candidates: result.state?.availableActions ?? [],
          view: result.state?.draft?.view ?? result.state?.view ?? null,
        };
      }
    }
  } catch (error) {
    if (token === battleUi.syncingToken) {
      battleUi.error = { code: "NetworkError", detail: error.message };
    }
  } finally {
    if (token === battleUi.syncingToken) {
      battleUi.syncing = false;
      render();
    }
  }
}

async function submitComposer() {
  if (battleUi.submitting || battleUi.syncing || !state?.view || state.view.status !== "Active") return;
  const steps = buildComposerSteps();
  battleUi.submitting = true;
  renderActionPanel();
  try {
    if (steps.length === 0) {
      const result = await requestJson(API.intent, { kind: "SubmitPlan", plan: { steps: [] } });
      if (result?.state) state = result.state;
      if (!result?.ack?.accepted) {
        setNotice(`行动被拒绝：${rejectDescription(result?.ack?.reject, result?.ack?.actionReject)}`);
        return;
      }
      resetComposerState();
      setNotice("");
      return;
    }
    if (battleUi.error) {
      setNotice(`当前草稿预计不可提交：${describeComposerError(battleUi.error)}`);
      return;
    }
    if (state.planPreview && !state.planPreview.accepted) {
      setNotice(`当前草稿预计不可提交：${state.planPreview.reject?.code ?? "Rejected"}`);
      return;
    }
    if (!state.draft?.draftId) return;
    const result = await requestJson(API.draft, {
      operation: "Confirm",
      draftId: state.draft.draftId,
    });
    if (result?.state) state = result.state;
    if (!result?.accepted) {
      const ack = result?.ack;
      setNotice(`行动被拒绝：${rejectDescription(ack?.reject, ack?.actionReject)}（草稿仍保留）`);
      return;
    }
    resetComposerState();
    setNotice("");
  } catch (error) {
    setNotice(`提交行动失败：${error.message}`);
  } finally {
    battleUi.submitting = false;
    render();
  }
}

function onActionPanelClick(event) {
  const target = event.target;
  const button = target?.closest?.("button");
  if (!button || button.disabled) return;
  if (battleUi.syncing || battleUi.submitting) return;
  if (button.id === "undoDraftBtn") {
    if (!battleUi.history.length) return;
    battleUi.composer = battleUi.history.pop();
    void syncComposer();
    return;
  }
  if (button.id === "resetDraftBtn") {
    pushComposerHistory();
    battleUi.composer = { order: battleUi.composer.order, prep: null, combat: null };
    void syncComposer();
    return;
  }
  if (button.id === "submitPlanBtn") {
    void submitComposer();
    return;
  }
  const composer = battleUi.composer;
  if (button.dataset.actionOrder) {
    const value = button.dataset.actionOrder;
    if (composer.order === value) return;
    pushComposerHistory();
    composer.order = value;
    void syncComposer();
    return;
  }
  if (button.dataset.prepKind) {
    const kind = button.dataset.prepKind;
    const targetPositionId = kind === "Swap" ? button.dataset.prepPosition : null;
    const targetId = kind === "Swap" && button.dataset.prepTarget != null ? Number(button.dataset.prepTarget) : null;
    const current = composer.prep;
    if (kind === "None" ? current == null : current?.kind === kind
        && (current?.targetUnitId ?? null) === targetId
        && (current?.targetPositionId ?? null) === targetPositionId) return;
    pushComposerHistory();
    composer.prep = kind === "None" ? null : { kind, targetUnitId: targetId, targetPositionId };
    void syncComposer();
    return;
  }
  if (button.dataset.combatKind) {
    const kind = button.dataset.combatKind;
    const targetId = (kind === "Attack" || kind === "Skill") && button.dataset.combatTarget !== undefined
      ? Number(button.dataset.combatTarget)
      : null;
    const current = composer.combat;
    const same = kind === "None"
      ? current == null
      : current?.kind === kind
        && (current?.targetUnitId ?? null) === targetId
        && (kind !== "Skill" || (current?.skillInstanceId === button.dataset.skillInstance
          && current?.skillOrderInstanceId === button.dataset.skillPlan
          && current?.optionId === Number(button.dataset.orderId)
          && current?.optionVersion === button.dataset.orderVersion));
    if (same) return;
    pushComposerHistory();
    if (kind === "None") composer.combat = null;
    else if (kind === "Skill") {
      composer.combat = {
        kind,
        targetUnitId: targetId,
        skillInstanceId: button.dataset.skillInstance ?? "",
        skillOrderInstanceId: button.dataset.skillPlan ?? "",
        optionId: Number(button.dataset.orderId),
        optionVersion: button.dataset.orderVersion ?? "",
      };
    } else composer.combat = { kind, targetUnitId: targetId };
    void syncComposer();
  }
}

function onBoardClick(event) {
  const target = event.target?.closest?.("[data-board-position]");
  if (!target || battleUi.syncing || battleUi.submitting) return;
  const positionId = target.dataset.boardPosition;
  const candidate = (prepOptionContext().candidates ?? []).find(item =>
    item.actionId === "prep.swap" && item.targetPositionId === positionId);
  if (!candidate) {
    setNotice("该位置已不再是当前角色的合法相邻目标，请查看最新战场状态。");
    return;
  }
  const current = battleUi.composer.prep;
  if (current?.kind === "Swap" && current.targetPositionId === positionId) return;
  pushComposerHistory();
  battleUi.composer.prep = {
    kind: "Swap",
    targetUnitId: candidate.targetUnitId ?? null,
    targetPositionId: positionId,
  };
  void syncComposer();
}

/* ---------- Old-style battle rendering ---------- */

function renderHeader() {
  const view = state.view;
  const metrics = view?.battle;
  const apiText = `API ${metaInfo?.apiVersion ?? view?.apiVersion ?? apiVersion ?? "-"}`;
  const apiPill = $("apiVersionPill");
  if (apiPill) {
    apiPill.textContent = apiText;
    apiPill.title = metaInfo
      ? `内容 ${metaInfo.content?.contentVersion ?? "-"} · ${metaInfo.content?.contentHash ?? ""}`
      : "";
  }
  let phaseText = "阶段 —";
  let phaseClass = "pill";
  if (view) {
    if (view.status === "Completed") phaseText = "阶段 结束";
    else if (view.status === "Faulted") { phaseText = "阶段 故障隔离"; phaseClass += " danger"; }
    else if (view.status === "Paused") phaseText = "阶段 暂停";
    else if (view.status === "Active") phaseText = `阶段 ${view.battle.phase === "Battle" ? "战斗" : view.battle.phase === "Setup" ? "准备" : view.battle.phase === "Reveal" ? "翻开" : "结束"}`;
    else phaseText = `阶段 ${view.status}`;
    if (view.status === "Active" && view.battle.phase === "Battle") phaseClass += " accent";
  }
  const phasePill = $("phasePill");
  if (phasePill) { phasePill.textContent = phaseText; phasePill.className = phaseClass; }
  $("roundPill").textContent = metrics ? `回合 ${metrics.round}` : "回合 —";
  $("tickPill").textContent = metrics ? `Tick ${metrics.worldTick}` : "Tick —";
  $("revisionPill").textContent = metrics ? `Rev ${metrics.revision}` : "Rev —";
  const viewerSide = state.hotSeat ? (state.activeSeat ?? "Player0") : (view?.viewer === "Player1" ? "Player1" : "Player0");
  $("viewerPill").textContent = `视角 ${sideLabel(viewerSide)}${state.hotSeat ? " · 热座" : ""}`;
  updateMetaDisplay();
}

function renderBoard() {
  const root = $("board");
  if (!root || !state.view) return;
  const battle = state.view.battle;
  const cellsPerSide = battleUi.cellsPerSide || 3;
  const totalCells = cellsPerSide * 2;
  const ownById = new Map((state.view.ownUnits ?? []).map((unit) => [unit.unitId, unit]));
  const positionByCell = new Map((battle.positions ?? []).map((position) => [position.cell, position]));
  const prepCandidates = prepOptionContext().candidates ?? [];
  const positionActions = new Map(prepCandidates
    .filter((candidate) => candidate.actionId === "prep.swap" && candidate.targetPositionId)
    .map((candidate) => [candidate.targetPositionId, candidate]));
  const canChoosePosition = battle.pendingUnitId != null
    && state.view.status === "Active"
    && !isAwaitingHandoff()
    && !battleUi.syncing && !battleUi.submitting;
  const parts = [];
  for (let cell = 1; cell <= totalCells; cell++) {
    const unit = battle.units.find((item) => item.cell === cell);
    const position = positionByCell.get(cell);
    const sideClass = cell <= cellsPerSide ? "side0" : "side1";
    if (!unit) {
      const action = canChoosePosition ? positionActions.get(position?.id) : null;
      const actionButton = action
        ? `<button type="button" class="position-action move" data-board-position="${htmlEscape(action.targetPositionId)}">移动到此空位</button>`
        : "";
      parts.push(`<div class="cell ${sideClass} empty ${action ? "position-target move-target" : ""}" data-position-id="${htmlEscape(position?.id ?? "")}"><span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? "—")}</span><span>空位</span>${actionButton}</div>`);
      continue;
    }
    const roleText = roleDisplayName(unit.roleId, unit.roleName);
    const pending = battle.pendingUnitId === unit.unitId;
    const full = unit.tickTarget > 0 && unit.progress >= unit.tickTarget;
    const hpPercent = unit.maxHp > 0 ? Math.max(0, Math.min(100, Math.round(unit.hp / unit.maxHp * 100))) : 0;
    const tickPercent = unit.tickTarget > 0 ? Math.max(0, Math.min(100, Math.round(unit.progress / unit.tickTarget * 100))) : 0;
    const badges = [`<span class="badge">${sideLabel(unit.side)}</span>`];
    if (unit.dead) badges.push(`<span class="badge danger">阵亡</span>`);
    else if (pending) badges.push(`<span class="badge gold">待行动</span>`);
    else if (unit.acted) badges.push(`<span class="badge">已行动</span>`);
    else if (full) badges.push(`<span class="badge gold">满格</span>`);
    const own = ownById.get(unit.unitId);
    const currentText = unit.currentWeaponId ? htmlEscape(weaponName(unit.currentWeaponId)) : "徒手";
    const revealed = unit.revealedWeaponIds ?? [];
    let reserveText;
    let reserveClass = "weapon-line";
    if (own?.reserveWeaponId) {
      reserveText = `${htmlEscape(weaponName(own.reserveWeaponId))}${revealed.includes(own.reserveWeaponId) ? "（已公开）" : "（仅己方可见）"}`;
    } else if (revealed.length) {
      const names = revealed.filter((id) => id !== unit.currentWeaponId).map((id) => weaponName(id));
      reserveText = names.length ? `${htmlEscape(names.join("、"))}（已公开）` : "—";
    } else if (unit.hasHiddenReserve) {
      reserveText = "暗置（未公开）";
      reserveClass = "weapon-hidden";
    } else {
      reserveText = "—";
    }
    const positionAction = canChoosePosition ? positionActions.get(position?.id) : null;
    const positionActionButton = positionAction
      ? `<button type="button" class="position-action swap" data-board-position="${htmlEscape(positionAction.targetPositionId)}">与此角色交换位置</button>`
      : "";
    parts.push(`<div class="cell ${sideClass} ${pending ? "pending" : ""} ${positionAction ? "position-target swap-target" : ""}" data-position-id="${htmlEscape(position?.id ?? unit.positionId ?? "")}">
      <span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? unit.positionId ?? "")}</span>
      <div class="unit-card ${unit.dead ? "dead" : ""}">
        <div class="unit-top"><span class="unit-name">${htmlEscape(roleText)}</span><span class="unit-owner">${sideLabel(unit.side)}</span></div>
        <div class="unit-persona">单位 #${unit.unitId}${unit.roleId ? ` · ${htmlEscape(unit.roleId)}` : ""}</div>
        <div class="unit-badges">${badges.join("")}</div>
        <div class="bar-label"><span>HP ${unit.hp}/${unit.maxHp}</span><span>${unit.dead ? "阵亡" : ""}</span></div>
        <div class="bar hp"><i class="${hpPercent <= 35 ? "low" : ""}" style="width:${hpPercent}%"></i></div>
        <div class="bar-label"><span>行动条 ${unit.progress}/${unit.tickTarget}</span><span>${unit.acted ? "已行动" : full ? "满格" : ""}</span></div>
        <div class="bar tick"><i class="${unit.acted ? "acted" : full ? "done" : ""}" style="width:${tickPercent}%"></i></div>
        <div class="weapon-line"><span class="label">当前</span> ${currentText}</div>
        <div class="${reserveClass}"><span class="label">备用</span> ${reserveText}</div>
      </div>
      ${positionActionButton}
    </div>`);
  }
  root.innerHTML = parts.join("");
}

function renderPreviewBox() {
  const composer = battleUi.composer;
  const steps = buildComposerSteps(composer);
  const lines = [];
  lines.push(`<div class="preview-line"><b>计划：</b>${htmlEscape(describeComposer(composer))}</div>`);
  const combatCtx = combatOptionContext();
  const actor = combatCtx.view?.battle?.units?.find((unit) => unit.unitId === battleUi.pendingId);
  if (actor) {
    const weapon = actor.currentWeaponId ? weaponName(actor.currentWeaponId) : "徒手";
    const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === battleUi.pendingId);
    const profile = ownActor?.currentWeapon;
    const profileText = profile
      ? `（${profile.targetMode === "Group" ? "群体" : profile.targetMode === "Random" ? "随机" : "单体"} 射程${profile.range}，${profile.hitCount}×${profile.damagePerHit}）`
      : "";
    lines.push(`<div class="preview-line"><b>交战视角：</b>格位 ${actor.cell} · 当前武器 ${htmlEscape(weapon)}${htmlEscape(profileText)}</div>`);
  }
  if (battleUi.error) {
    return `<div class="preview-box error"><div class="preview-title">预览拒绝</div><div>${htmlEscape(describeComposerError(battleUi.error))}</div>${lines.join("")}</div>`;
  }
  if (steps.length === 0) {
    lines.push(`<div class="preview-line muted">当前草稿：无行动（空过，不占锁槽，直接结束本次行动）。</div>`);
  } else if (state.planPreview) {
    if (!state.planPreview.accepted) {
      const rej = state.planPreview.reject;
      const stepText = rej && rej.stepIndex >= 0 ? `（步骤 ${rej.stepIndex + 1}）` : "";
      lines.push(`<div class="callout danger">预计拒绝：${htmlEscape(rej?.code ?? "Rejected")}${stepText}</div>`);
    } else {
      lines.push(`<div class="callout">预计校验通过：共 ${steps.length} 步。</div>`);
    }
    for (const stepPreview of state.planPreview.steps ?? []) {
      const step = (state.draft?.steps ?? steps)[stepPreview.stepIndex] ?? steps[stepPreview.stepIndex];
      const lock = stepPreview.lockSlot ? (LOCK_SLOT_LABELS[stepPreview.lockSlot] ?? stepPreview.lockSlot) : "—";
      let detail = "";
      if (stepPreview.reject) {
        detail = `<div class="muted small">预计拒绝：${htmlEscape(stepPreview.reject.code)}</div>`;
      } else if ((stepPreview.effects ?? []).length) {
        detail = `<div class="muted small">预计：${htmlEscape(stepPreview.effects.map(previewEffectDescription).join("；"))}</div>`;
      }
      lines.push(`<div class="preview-line">第 ${stepPreview.stepIndex + 1} 步 [${htmlEscape(lock)}] ${htmlEscape(describeComposerStep(step))}${detail}</div>`);
    }
    const effects = (state.planPreview.steps ?? []).flatMap((step) => step.effects ?? []);
    if (effects.some((effect) => effect.kind === "RandomChoice")) {
      lines.push(`<div class="callout warn">随机部分：结算时由服务端随机源决定；预览不消耗随机数、不预支随机结果。</div>`);
    }
  } else {
    lines.push(`<div class="muted small">${battleUi.syncing ? "正在刷新服务端预览…" : "等待服务端预览…"}</div>`);
  }
  const hasError = Boolean(battleUi.error || (state.planPreview && !state.planPreview.accepted));
  return `<div class="preview-box${hasError ? " error" : ""}"><div class="preview-title">${battleUi.syncing ? "服务端预览（刷新中…）" : "服务端预览（只读）"}</div>${lines.join("")}</div>`;
}


function renderActionPanel() {
  const panel = $("actionPanel");
  const banner = $("pendingBanner");
  if (!panel) return;
  const view = state.view;
  if (!view) { panel.innerHTML = ""; if (banner) banner.hidden = true; return; }
  const status = view.status;
  if (status === "Completed") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">对局已结束。查看下方结果，或在「对局与回放」中开始新对局 / 导入回放。</div>`;
    return;
  }
  if (status === "Faulted") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="error-card">会话已故障隔离：不能继续推进或提交。可在「对局与回放」开始新对局或导入回放。</div>`;
    return;
  }
  if (status === "Paused") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">会话处于历史暂停状态；本页不提供控制端点，请开始新对局或导入回放。</div>`;
    return;
  }
  if (status !== "Active") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">等待会话进入可行动状态。</div>`;
    return;
  }
  if (isAwaitingHandoff()) {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">请先完成设备交接。</div>`;
    return;
  }
  const pendingId = view.battle.pendingUnitId;
  if (pendingId == null) {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">行动条推进中：${battleUi.autoTick
      ? `页面每 ${battleUi.tickSpeed} ms 显式提交一次 <code>AdvanceTick</code>（宿主表现层定时，可暂停 / 调速）`
      : "自动推进已暂停，点击「继续推进」或「推进 1 tick」"}。产生满格单位后世界暂停并等待该方指派行动。</div>`;
    return;
  }
  const pendingUnit = view.battle.units.find((unit) => unit.unitId === pendingId);
  if (!pendingUnit) {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="error-card">待行动单位不在当前快照中。</div>`;
    return;
  }
  const branchView = state.draft?.view ?? view;
  const branchActor = branchView.battle.units.find((unit) => unit.unitId === pendingId) ?? pendingUnit;
  const roleText = roleDisplayName(branchActor.roleId, branchActor.roleName);
  const branchWeapon = branchActor.currentWeaponId ? weaponName(branchActor.currentWeaponId) : "徒手";
  if (banner) {
    banner.hidden = false;
    banner.innerHTML = `<b>待指派行动</b>：${htmlEscape(roleText)}（${sideLabel(pendingUnit.side)}）· 格位 ${branchActor.cell} · 当前武器 ${htmlEscape(branchWeapon)} · 行动条 ${branchActor.progress}/${branchActor.tickTarget}`;
  }

  const composer = battleUi.composer;
  const disabled = battleUi.syncing || battleUi.submitting ? " disabled" : "";
  const orderButtons = [["PrepFirst", "先整备后交战"], ["CombatFirst", "先交战后整备"]].map(([value, label]) =>
    `<button type="button" class="btn subtle ${composer.order === value ? "sel" : ""}" data-action-order="${value}"${disabled}>${label}</button>`
  ).join("");

  const prepCtx = prepOptionContext();
  const prepCandidates = prepCtx.candidates ?? [];
  const hasSwitch = prepCandidates.some((candidate) => candidate.actionId === "prep.switch");
  const swapPositions = [...new Map(prepCandidates
    .filter((candidate) => candidate.actionId === "prep.swap" && candidate.targetPositionId)
    .map((candidate) => [candidate.targetPositionId, candidate])).values()];
  let prepHtml = `<button type="button" class="btn subtle ${composer.prep == null ? "sel" : ""}" data-prep-kind="None"${disabled}>无整备</button>`;
  if (hasSwitch) {
    prepHtml += `<button type="button" class="btn subtle ${composer.prep?.kind === "Switch" ? "sel" : ""}" data-prep-kind="Switch"${disabled}>换武器</button>`;
  }
  for (const candidate of swapPositions) {
    const targetId = candidate.targetUnitId ?? null;
    const positionId = candidate.targetPositionId;
    const active = composer.prep?.kind === "Swap" && composer.prep.targetPositionId === positionId;
    const label = targetId != null
      ? `换位 → ${htmlEscape(unitLabelFor(targetId, prepCtx.view))}`
      : `移动 → 空位 ${htmlEscape(positionId)}`;
    prepHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-prep-kind="Swap" data-prep-position="${htmlEscape(positionId)}" ${targetId != null ? `data-prep-target="${targetId}"` : ""}${disabled}>${label}</button>`;
  }

  const combatCtx = combatOptionContext();
  const combatCandidates = combatCtx.candidates ?? [];
  const attackCandidates = combatCandidates.filter((candidate) => candidate.actionId === "combat.attack");
  const skillCandidates = combatCandidates.filter((candidate) => candidate.actionId === "combat.use_skill");
  let combatHtml = `<button type="button" class="btn subtle ${composer.combat == null ? "sel" : ""}" data-combat-kind="None"${disabled}>无交战操作</button>`;
  if (!attackCandidates.length) {
    combatHtml += `<span class="option-label">攻击：射程内没有合法敌人</span>`;
  } else {
    const seen = new Set();
    for (const candidate of attackCandidates) {
      const targetId = candidate.targetUnitId ?? null;
      const key = `attack:${targetId ?? "auto"}`;
      if (seen.has(key)) continue;
      seen.add(key);
      const active = composer.combat?.kind === "Attack" && (composer.combat.targetUnitId ?? null) === targetId;
      if (targetId == null) {
        const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === pendingId);
        const mode = ownActor?.currentWeapon?.targetMode ?? "Single";
        const modeLabel = mode === "Random"
          ? "随机攻击（自动选取射程内目标）"
          : mode === "Group" ? "群体攻击（射程内全部敌人）" : "攻击";
        combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack"${disabled}>${modeLabel}</button>`;
      } else {
        combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack" data-combat-target="${targetId}"${disabled}>攻击 → ${htmlEscape(unitLabelFor(targetId, combatCtx.view))}</button>`;
      }
    }
  }
  if (!skillCandidates.length) {
    combatHtml += `<span class="option-label">技能：当前武器无可用技能或无合法目标</span>`;
  } else {
    const seenSkill = new Set();
    for (const candidate of skillCandidates) {
      const targetId = candidate.targetUnitId ?? null;
      const skill = candidate.skill;
      const key = `skill:${candidate.skillInstanceId ?? "?"}:${candidate.skillOrderInstanceId ?? "?"}:${targetId ?? "auto"}`;
      if (seenSkill.has(key)) continue;
      seenSkill.add(key);
      const active = composer.combat?.kind === "Skill"
        && composer.combat.skillInstanceId === candidate.skillInstanceId
        && composer.combat.skillOrderInstanceId === candidate.skillOrderInstanceId
        && (composer.combat.targetUnitId ?? null) === targetId;
      const effectWord = skill?.effect === "Heal" ? "治疗" : "伤害";
      const skillLabel = skill ? `${skill.name}（${effectWord} ${skill.value} · 射程 ${skill.range}）` : "主动技能";
      const orderInfo = findSkillOrderInstance(combatCtx.view, candidate.skillInstanceId, candidate.skillOrderInstanceId);
      const planLabel = orderInfo?.order ? ` · 订单需求 ${orderInfo.order.totalJars} Jar · 触发 Lv.${orderInfo.order.resolvedLevel}` : "";
      const choiceLabel = `技能·${skillLabel}（订单 ${candidate.skillOrderInstanceId ?? "-"}${planLabel}）`;
      const label = targetId == null ? choiceLabel : `${choiceLabel} → ${unitLabelFor(targetId, combatCtx.view)}`;
      combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Skill" data-skill-instance="${htmlEscape(candidate.skillInstanceId ?? "")}" data-skill-plan="${htmlEscape(candidate.skillOrderInstanceId ?? "")}" data-order-id="${candidate.optionId ?? ""}" data-order-version="${htmlEscape(candidate.optionVersion ?? "")}"${targetId != null ? ` data-combat-target="${targetId}"` : ""}${disabled}>${htmlEscape(label)}</button>`;
    }
  }

  const steps = buildComposerSteps(composer);
  const canSubmit = !battleUi.syncing && !battleUi.submitting && !battleUi.error
    && (steps.length === 0 || Boolean(state.planPreview?.accepted));
  const historyDisabled = battleUi.history.length === 0 || battleUi.syncing || battleUi.submitting ? " disabled" : "";
  panel.innerHTML = `<div class="action-card">
    <div class="action-unit-row">
      <div><span class="who">${htmlEscape(roleText)}</span>
        <span class="meta">${sideLabel(pendingUnit.side)} · 格位 ${branchActor.cell} · HP ${branchActor.hp}/${branchActor.maxHp} · 当前 ${htmlEscape(branchWeapon)} · 行动条 ${branchActor.progress}/${branchActor.tickTarget}</span>
      </div>
      <span class="pill accent">两把行动锁</span>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>① 执行顺序</span><span class="sub">两把锁都占用时决定先后；只占一把时无影响</span></div>
      <div class="option-row">${orderButtons}</div>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>② 整备锁（至多一项）</span><span class="sub">位置交换 / 空位移动 / 换武器三选一；也可直接点击战场高亮目标</span></div>
      <div class="option-row">${prepHtml}</div>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>③ 交战锁（至多一项）</span><span class="sub">攻击 / 技能互斥；技能由其技能实例的订单槽交付触发</span></div>
      <div class="option-row">${combatHtml}</div>
    </div>
    ${renderPreviewBox()}
    <div class="draft-actions">
      <button type="button" class="btn subtle" id="undoDraftBtn"${historyDisabled}>撤销草稿改动</button>
      <button type="button" class="btn subtle" id="resetDraftBtn"${battleUi.syncing || battleUi.submitting ? " disabled" : ""}>清空草稿</button>
      <button type="button" class="btn primary" id="submitPlanBtn"${canSubmit ? "" : " disabled"}>${battleUi.submitting ? "提交中…" : "提交行动 · 结算"}</button>
      <span class="muted small">当前草稿：${htmlEscape(describeComposer(composer))}</span>
    </div>
  </div>`;
}

function renderSideSummary() {
  const root = $("sideSummary");
  if (!root) return;
  if (!state.view || state.preparation) { root.innerHTML = ""; return; }
  const view = state.view;
  const info = `<div class="summary-card">
    <h3>对局信息</h3>
    <div class="kv"><span>随机种子</span><b>${htmlEscape(state.seed ?? lastSeed ?? "—")}</b></div>
    <div class="kv"><span>内容版本</span><code>${htmlEscape(metaInfo?.content?.contentVersion ?? "—")}</code></div>
    <div class="kv"><span>修订号</span><b>${view.battle.revision}</b></div>
    <div class="kv"><span>当前视角</span><b>${sideLabel(state.hotSeat ? (state.activeSeat ?? "Player0") : (view.viewer === "Player1" ? "Player1" : "Player0"))}${state.hotSeat ? "（热座）" : ""}</b></div>
  </div>`;
  const sides = ["Player0", "Player1"].map((side, index) => {
    const units = view.battle.units.filter((unit) => unit.side === side).sort((a, b) => a.cell - b.cell);
    const unitsHtml = units.length
      ? units.map((unit) => `<div class="side-unit ${unit.dead ? "dead" : ""}"><span>${htmlEscape(roleDisplayName(unit.roleId, unit.roleName))} · 格${unit.cell}</span><span class="muted">HP ${unit.hp}/${unit.maxHp} · ${unit.acted ? "已行动" : `进度 ${unit.progress}/${unit.tickTarget}`}</span></div>`).join("")
      : `<div class="muted small">尚未上阵</div>`;
    return `<div class="side-card side-${index}"><h3>${sideLabel(side)}</h3><div class="side-units">${unitsHtml}</div></div>`;
  }).join("");
  const rules = `<details class="rules-card">
    <summary>规则速览</summary>
    <ul>
      <li>每回合每名存活单位恰好行动一次；行动条满格后世界暂停，等待该方指派行动。</li>
      <li>一次行动由整备锁（位置交换、移动到相邻空位、换武器三选一）与交战锁（攻击 / 技能 / 订单三选一）组成，执行顺序可选，也可以空过。</li>
      <li>先编排、看服务端预览、再结算；换武器或换位后的下一把锁按分支新状态计算合法目标，失效步骤跳过且不付代价。</li>
      <li>使用技能不消耗武器；只有角色自有技能和当前武器技能可用，备用武器技能不会进入可用集合。技能必须完成其绑定订单并成功交付资源后才触发效果。</li>
      <li>伤害、治疗、阵亡、订单阶段与资源世界均由权威会话唯一结算；页面只展示公开快照、预览与事件。</li>
    </ul>
  </details>`;
  root.innerHTML = `${info}<div class="side-summary-grid">${sides}</div>${rules}`;
}

function renderDomainPanel() {
  const root = $("domain");
  const panel = $("domainPanel");
  if (!root || !panel) return;
  const view = state.view;
  const visible = Boolean(view && view.status !== "Setup" && !state.preparation);
  panel.hidden = !visible;
  root.replaceChildren();
  if (!visible) return;
  const branch = state.draft?.view ?? view;
  appendOwnDomains(root, branch);
}

function renderResultPanel() {
  const panel = $("resultPanel");
  if (!panel) return;
  const view = state.view;
  const done = view?.status === "Completed";
  panel.hidden = !done;
  if (!done) return;
  const battle = view.battle;
  let title = "对局结束";
  if (battle.outcome === "Player0Win") title = state.hotSeat ? "玩家一获胜" : "你获胜";
  else if (battle.outcome === "Player1Win") title = state.hotSeat ? "玩家二获胜" : "对手获胜";
  else if (battle.outcome === "Draw") title = "平局";
  $("resultTitle").textContent = title;
  const digest = state.replayDigest ? ` · 回放摘要 ${String(state.replayDigest).slice(0, 16)}…` : "";
  $("resultText").textContent = `第 ${battle.round} 回合 · Tick ${battle.worldTick} · 修订号 ${battle.revision} · 随机种子 ${state.seed ?? lastSeed ?? "—"}${digest}`;
}

function renderEvents() {
  const log = $("eventLog");
  const pill = $("eventCountPill");
  const events = state?.events ?? [];
  if (pill) pill.textContent = `${events.length} 条`;
  if (!log) return;
  if (!events.length) {
    log.innerHTML = `<div class="empty-state">暂无事件。准备锁定、翻开、tick 与战斗行动会按时间顺序记录在这里。</div>`;
    return;
  }
  const recent = events.slice(-200);
  log.innerHTML = recent.map((event) => {
    const tone = EVENT_TONES[event.kind] ? ` ${EVENT_TONES[event.kind]}` : "";
    const cause = event.causeSequence != null
      ? ` <button type="button" class="cause-link" data-cause-sequence="${event.causeSequence}">定位 #${event.causeSequence}</button>`
      : "";
    return `<div class="event-item${tone}" id="event-${event.sequence}">
      <span class="event-seq">#${event.sequence}</span>
      <span class="event-kind">${htmlEscape(EVENT_LABELS[event.kind] ?? event.kind)}</span>
      <span class="event-text">${htmlEscape(formatEvent(event))}${cause}</span>
    </div>`;
  }).join("");
  log.scrollTop = log.scrollHeight;
}

function renderBattleHandoff() {
  const overlay = $("handoverOverlay");
  if (!overlay) return;
  const awaiting = isAwaitingHandoff();
  overlay.hidden = !awaiting;
  if (!awaiting) return;
  cancelAutoTick();
  const nextSeat = state.pendingSeat;
  const pendingId = state.view?.battle?.pendingUnitId ?? null;
  const unit = (state.view?.battle?.units ?? []).find((item) => item.unitId === pendingId);
  $("handoverTitle").textContent = `请将设备交给${sideLabel(nextSeat)}`;
  $("handoverText").textContent = unit
    ? `轮到${sideLabel(nextSeat)}行动：${roleDisplayName(unit.roleId, unit.roleName)}（单位 #${unit.unitId}，格位 ${unit.cell}）已满格待指派。交接期间页面只保留公开战场；点击确认后由该席接手视角。`
    : `轮到${sideLabel(nextSeat)}行动。点击确认后由该席接手视角。`;
}

function updateBattleControls() {
  const autoBtn = $("autoTickBtn");
  const speed = $("tickSpeed");
  const once = $("tickOnceBtn");
  if (!autoBtn) return;
  const active = Boolean(state?.view && state.view.status === "Active" && !state.preparation);
  const pending = state?.view?.battle?.pendingUnitId != null;
  const awaiting = isAwaitingHandoff();
  autoBtn.textContent = battleUi.autoTick ? "暂停推进" : "继续推进";
  autoBtn.disabled = !active;
  if (speed) speed.disabled = !active;
  if (once) once.disabled = !active || pending || awaiting || battleUi.ticking || battleUi.submitting;
}

function renderTelemetry() {
  const panel = $("telemetryPanel");
  const root = $("telemetrySummary");
  const report = state?.telemetry;
  if (!panel || !root) return;
  panel.hidden = !report || Boolean(state?.preparation);
  root.replaceChildren();
  if (panel.hidden) return;
  const viewer = report.viewer === "Spectator" ? "公开观众视角" : sideName(report.viewer);
  $("telemetryRevision").textContent = "Rev " + report.publicRevision;
  root.appendChild(el("div", "telemetry-meta", "基于 " + viewer + " 的已过滤投影 · 统计修订 " + report.publicRevision));
  const metrics = [["事件", report.eventCount], ["回合", report.roundCount], ["世界 Tick", report.tickCount], ["行动步骤", report.actionStepsExecuted], ["跳过步骤", report.actionStepsSkipped], ["伤害事件", report.damageEvents], ["治疗事件", report.healingEvents], ["阵亡", report.deaths], ["换位", report.swaps], ["换武器", report.weaponSwitches], ["武器消耗", report.weaponConsumptions], ["订单执行", report.orderActions], ["订单交付", report.orderActionsDelivered], ["装配变化", report.assemblyChanges]];
  const grid = el("div", "telemetry-grid");
  for (const [label, value] of metrics) { const card = el("div", "telemetry-metric"); card.appendChild(el("span", "", label)); card.appendChild(el("b", "", value ?? 0)); grid.appendChild(card); }
  root.appendChild(grid);
  const appendBreakdown = (label, values, mapper = (key) => key) => {
    const details = el("details", "telemetry-breakdown"); details.appendChild(el("summary", "", label));
    const entries = Object.entries(values ?? {}).sort(([a], [b]) => a.localeCompare(b));
    if (!entries.length) details.appendChild(el("div", "muted small", "暂无记录。"));
    for (const [key, value] of entries) { const row = el("div", "telemetry-row"); row.appendChild(el("span", "", mapper(key))); row.appendChild(el("b", "", value)); details.appendChild(row); }
    root.appendChild(details);
  };
  appendBreakdown("事件类型分布", report.eventsByKind, (key) => EVENT_LABELS[key] ?? key);
  appendBreakdown("执行动作分布", report.actionsByKind);
  appendBreakdown("订单结果分布", report.orderOutcomes, (key) => orderStageLabel(key));
}
function renderBattle() {
  renderBoard();
  renderActionPanel();
  renderSideSummary();
  renderTelemetry();
  renderDomainPanel();
  renderResultPanel();
  updateBattleControls();
}

function render() {
  if (!state) {
    renderHandoff();
    return;
  }
  lastSeed = state.seed ?? lastSeed;
  if (state.preparation) {
    rememberCatalog(state.preparation);
    renderPreparation();
    renderBattleHandoff();
    cancelAutoTick();
    return;
  }
  syncBattleTurnFromState();
  $("prepRoot").classList.add("hidden");
  $("battleRoot").classList.remove("hidden");
  renderHeader();
  renderBattle();
  renderEvents();
  renderBattleWorkspace();
  renderBattleHandoff();
  scheduleAutoTick();
}

/* ---------- Auto tick / actions ---------- */

function scheduleAutoTick() {
  cancelAutoTick();
  updateBattleControls();
  const view = state?.view;
  if (!state || state.preparation || !view || view.status !== "Active") return;
  if (isAwaitingHandoff()) return;
  if (view.battle.pendingUnitId != null) return;
  if (!battleUi.autoTick || battleUi.ticking || battleUi.submitting || battleUi.syncing) return;
  battleUi.timer = setTimeout(() => { void tickOnce(); }, battleUi.tickSpeed);
}

async function tickOnce(manual = false) {
  if (battleUi.ticking || battleUi.submitting || battleUi.syncing) return;
  const view = state?.view;
  if (!state || state.preparation || !view || view.status !== "Active") return;
  if (view.battle.pendingUnitId != null || isAwaitingHandoff()) return;
  cancelAutoTick();
  // Clicking the one-step control is an explicit request for manual time:
  // pause auto-run so the render after this tick cannot schedule another one.
  if (manual) battleUi.autoTick = false;
  battleUi.ticking = true;
  updateBattleControls();
  try {
    const result = await requestJson(API.intent, { kind: "AdvanceTick" });
    if (result?.state) state = result.state;
    if (!result?.ack?.accepted) {
      setNotice(`推进被拒绝：${rejectDescription(result?.ack?.reject, result?.ack?.actionReject)}`);
      battleUi.autoTick = false;
    }
  } catch (error) {
    setNotice(`推进失败：${error.message}`);
    battleUi.autoTick = false;
  } finally {
    battleUi.ticking = false;
    render();
  }
}

/* ---------- Session / replay ---------- */

async function startNewGame() {
  if (busy) return;
  const raw = $("seedInput")?.value?.trim() ?? "";
  let seed = null;
  if (raw !== "") {
    const parsed = Number(raw);
    if (!Number.isSafeInteger(parsed) || parsed < 0) {
      setNotice("种子必须是非负安全整数。");
      return;
    }
    seed = parsed;
  }
  busy = true;
  try {
    const next = await requestJson(API.newGame, { seed });
    state = next;
    lastSeed = state.seed ?? null;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    prepActiveTab = "roster";
    battleActiveTab = "battle";
    battleActiveTab = "battle";
    prepNotice = "";
    resetBattleRuntime();
    if ($("replayText")) $("replayText").value = "";
    setNotice("");
    render();
  } catch (error) {
    setNotice(`新对局失败：${error.message}`);
  } finally {
    busy = false;
  }
}

async function exportSessionTranscript() {
  try {
    const response = await fetch(API.exportTranscript);
    const text = await response.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* keep raw */ }
    if (!response.ok) {
      setNotice(`导出回放失败：${data?.error ?? `HTTP ${response.status}`}`);
      return;
    }
    $("replayText").value = JSON.stringify(data ?? JSON.parse(text), null, 2);
    setNotice("回放已导出到文本框。", true);
  } catch (error) {
    setNotice(`导出回放失败：${error.message}`);
  }
}

async function importSessionTranscript() {
  const raw = $("replayText")?.value?.trim() ?? "";
  if (!raw) { setNotice("请先粘贴回放 JSON。"); return; }
  let parsed;
  try { parsed = JSON.parse(raw); } catch { setNotice("回放 JSON 语法无效。"); return; }
  try {
    const response = await fetch(API.importTranscript, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(parsed),
    });
    const text = await response.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* raw */ }
    if (!response.ok) {
      setNotice(`回放被拒绝：${data?.error ?? `HTTP ${response.status}`}`);
      return;
    }
    state = data;
    lastSeed = state.seed ?? null;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    prepNotice = "";
    resetBattleRuntime();
    setNotice("回放已导入并重建对局。", true);
    render();
  } catch (error) {
    setNotice(`回放导入失败：${error.message}`);
  }
}

function toggleAutoTick() {
  battleUi.autoTick = !battleUi.autoTick;
  renderActionPanel();
  scheduleAutoTick();
}

function changeTickSpeed(value) {
  const parsed = Number(value);
  battleUi.tickSpeed = Number.isFinite(parsed) && parsed > 0 ? parsed : 520;
  renderActionPanel();
  scheduleAutoTick();
}

async function boot() {
  $("newGameBtn").addEventListener("click", () => { void startNewGame(); });
  $("resultNewBtn").addEventListener("click", () => { void startNewGame(); });
  $("exportReplayBtn").addEventListener("click", () => { void exportSessionTranscript(); });
  $("importReplayBtn").addEventListener("click", () => { void importSessionTranscript(); });
  $("actionPanel").addEventListener("click", onActionPanelClick);
  $("board").addEventListener("click", onBoardClick);
  $("autoTickBtn").addEventListener("click", toggleAutoTick);
  $("tickSpeed").addEventListener("change", (event) => changeTickSpeed(event.target.value));
  $("tickOnceBtn").addEventListener("click", () => { void tickOnce(true); });
  $("handoverBtn").addEventListener("click", () => { void handoffSeat(); });
  $("battleWorkspaceNav").addEventListener("click", (event) => {
    const control = event.target?.closest?.("[data-battle-tab]");
    if (!control) return;
    battleActiveTab = control.dataset.battleTab;
    renderBattleWorkspace();
  });
  $("eventLog").addEventListener("click", (event) => {
    const link = event.target?.closest?.(".cause-link");
    if (!link) return;
    const sequence = Number(link.dataset.causeSequence);
    if (Number.isFinite(sequence)) focusEventRow(sequence);
  });
  try {
    const metaResponse = await fetch(API.meta);
    if (metaResponse.ok) {
      metaInfo = await metaResponse.json();
      if (metaInfo?.apiVersion) apiVersion = metaInfo.apiVersion;
      rememberMetaCatalog(metaInfo?.catalog);
      updateMetaDisplay();
    }
  } catch {
    // Non-fatal; state load reports connectivity problems.
  }
  try {
    const response = await fetch(API.state);
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    state = await response.json();
    lastSeed = state.seed ?? null;
    render();
  } catch (error) {
    setNotice(`无法加载对局状态：${error.message}`);
  }
}

void boot();
