"use strict";

const API = {
  meta: "/api/meta",
  state: "/api/state",
  newGame: "/api/new",
  intent: "/api/intent",
  draft: "/api/draft",
  preparation: "/api/preparation",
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
  WeaponSwitched: "切换武器",
  WeaponConsumed: "武器消耗",
  OrderActionResolved: "订单行动",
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
let draftActorId = null;
let apiVersion = "-";
let lastSeed = null;
let handoff = null;
let prepNotice = "";
let prepEditing = {};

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
  DuplicateWeapon: "同一席不能重复使用武器",
  CellOutOfRange: "格位超出本席范围",
  CellOccupied: "格位已被本席其他单位占用",
  IncompleteRoster: "三个槽位都编成后才能锁定",
  StaleRevision: "编成状态已变化，请按最新显示重试",
  AlreadyConsumed: "编成已经用于本局，不能再修改",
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

function setNotice(message) {
  const box = $("notice");
  if (!message) {
    box.classList.add("hidden");
    box.textContent = "";
    return;
  }
  box.textContent = message;
  box.classList.remove("hidden");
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
  draftActorId = opened.state.view.battle.pendingUnitId ?? null;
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
  if (draftActorId != null) {
    const actor = units.find((u) => u.unitId === draftActorId);
    if (actor) return actor;
  }
  const publicUnits = new Map((state?.view?.ownUnits ?? []).map((u) => [u.unitId, u]));
  const changed = units.find((u) => {
    const before = publicUnits.get(u.unitId);
    return before && JSON.stringify(before) !== JSON.stringify(u);
  });
  return changed ?? ownUnit(view);
}

function formatEvent(event) {
  const parts = [];
  if (event.unitId != null) parts.push(`单位 ${event.unitId}`);
  if (event.targetUnitId != null) parts.push(`→ 单位 ${event.targetUnitId}`);
  if (event.amount != null) parts.push(`数值 ${event.amount}`);
  if (event.beforeHp != null && event.afterHp != null) parts.push(`HP ${event.beforeHp}→${event.afterHp}`);
  if (event.fromCell != null && event.toCell != null) parts.push(`格位 ${event.fromCell}→${event.toCell}`);
  if (event.round != null) parts.push(`回合 ${event.round}`);
  if (event.worldTick != null) parts.push(`tick ${event.worldTick}`);
  if (event.actionId) parts.push(`动作 ${event.actionId}`);
  if (event.outcome) parts.push(`结果 ${OUTCOME_LABELS[event.outcome] ?? event.outcome}`);
  if (event.orderId != null) parts.push(`订单 #${event.orderId}`);
  if (event.deliveredJars != null) parts.push(`交付 ${event.deliveredJars}/${event.totalJars ?? "?"}`);
  if (event.actualCost != null) parts.push(`实际消耗 ${event.actualCost}`);
  if (event.weaponId) parts.push(`武器 ${event.weaponId}`);
  if (event.otherWeaponId) parts.push(`后备 ${event.otherWeaponId}`);
  if (event.detail) parts.push(event.detail);
  if (event.rejectCode) parts.push(`拒绝 ${event.rejectCode}`);
  if (event.fromVersion != null && event.toVersion != null) parts.push(`版本 ${event.fromVersion}→${event.toVersion}`);
  return parts.join(" · ");
}

function renderHeader() {
  const view = state.view;
  const battle = view.battle;
  $("metaApi").textContent = view.apiVersion;
  $("metaSeed").textContent = String(state.seed);
  const pill = $("statusPill");
  pill.textContent = STATUS_LABELS[view.status] ?? view.status;
  pill.className = "pill " + String(view.status).toLowerCase();
  $("roundInfo").textContent = `回合 ${battle.round}`;
  $("tickInfo").textContent = `tick ${battle.worldTick}`;
  $("phaseInfo").textContent = `阶段 ${battle.phase}`;
  $("aiNote").textContent = state.aiNote ?? "";
}

function renderBanner() {
  const banner = $("banner");
  const view = state.view;
  if (view.status !== "Completed") {
    banner.className = "banner hidden";
    banner.textContent = "";
    return;
  }
  const outcome = view.battle.outcome;
  const label = OUTCOME_LABELS[outcome] ?? outcome;
  banner.className = "banner " + (outcome === "Player1Win" ? "loss" : outcome === "Draw" ? "draw" : "");
  banner.textContent = `对局结束：${label}`;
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
    const mine = unit.side === "Player0";
    const pending = battle.pendingUnitId === unit.unitId;
    const card = el("div", `unit ${mine ? "p0" : "p1"}${pending ? " pending" : ""}${unit.dead ? " dead" : ""}`);

    const head = el("div", "unit-head");
    const left = el("div");
    left.appendChild(el("div", "unit-name", `${mine ? "你" : "对手"} · ${unit.roleName ?? unitName(unit.unitId)}`));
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
    add("后备", unit.hasHiddenReserve ? "存在（未揭示）" : "无");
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
    const stateText = own.dead ? "已倒下" : own.unitId === view.battle.pendingUnitId ? "待行动" : "观察中";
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
    ["资源区", `${domain.jarCount}/${domain.jarCapacity} 罐 · 液容量 ${domain.liquidCapacity}`],
    ["装配版本", String(domain.assemblyVersion)],
    ["域内世界 tick", String(domain.lastWorldTick)],
    ["后端版本", String(domain.backendVersion)],
    ["冻结", domain.frozen ? `是（${domain.frozenReason ?? "-"}）` : "否"],
    ["己方武器", `当前 ${own.currentWeaponId ?? "无"} · 后备 ${own.reserveWeaponId ?? "无"}`],
  ];
  for (const [label, value] of rows) {
    const row = el("div", "row");
    row.appendChild(el("span", "muted", label));
    row.appendChild(el("span", "", value));
    root.appendChild(row);
  }

  root.appendChild(el("div", "group-label", "模块实例"));
  for (const module of domain.modules) {
    const row = el("div", "module");
    const left = el("span");
    left.appendChild(el("span", `dot ${module.installed && module.enabled ? "on" : "off"}`));
    left.appendChild(el("span", "", `${MODULE_KINDS[module.kind] ?? module.kind} · ${module.definitionId}`));
    row.appendChild(left);
    row.appendChild(el("span", "id", `#${module.moduleId}${module.installed && module.enabled ? "" : "（停用/未装）"}`));
    root.appendChild(row);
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
  }
}

function renderActions() {
  const root = $("actions");
  root.replaceChildren();
  const view = state.view;
  if (view.status !== "Active") {
    root.appendChild(el("div", "empty-note", view.status === "Completed" ? "对局已结束，可点击右上角「新对局」。" : "等待会话进入可行动状态。"));
    return;
  }

  const battle = view.battle;
  if (!state.awaitingHuman) {
    root.appendChild(el("div", "empty-note", "当前没有轮到你行动（等待读条或对手处理）。"));
    const group = el("div", "group");
    group.appendChild(button("推进时间（AdvanceTick）", () => submitIntent({ kind: "AdvanceTick" }), "secondary"));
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

  const branchView = state.draft?.view ?? view;
  const enemies = branchView.battle.units.filter((u) => u.side !== "Player0" && !u.dead);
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
  if (!enemies.length) {
    attackGroup.appendChild(el("span", "muted", "没有可指定的存活敌方单位。"));
  }
  for (const enemy of enemies) {
    attackGroup.appendChild(
      button(`攻击 ${unitName(enemy.unitId)}（HP ${enemy.hp}/${enemy.maxHp}）`, () => {
        appendDraftStep({ actionId: "combat.attack", targetUnitId: enemy.unitId });
      })
    );
  }
  root.appendChild(attackGroup);

  root.appendChild(el("div", "group-label", "订单行动（加入草稿：combat.order · 读数令牌）"));
  const orderGroup = el("div", "group");
  if (!feasibleOrders.length) {
    orderGroup.appendChild(el("span", "muted", "暂无可行订单读数（等生产器交付资源后再看）。"));
  }
  for (const readout of feasibleOrders) {
    orderGroup.appendChild(
      button(
        `执行订单 #${readout.moduleId}（总罐 ${readout.totalJars} · 预计成本 ${readout.plannerCost}）`,
        () => {
          appendDraftStep({
            actionId: "combat.order",
            optionId: readout.moduleId,
            optionVersion: readout.token,
          });
        },
        "order"
      )
    );
  }
  root.appendChild(orderGroup);

  root.appendChild(el("div", "group-label", "整备与其他"));
  const misc = el("div", "group");
  if (own?.reserveWeaponId) {
    misc.appendChild(
      button(`切换后备武器（${own.reserveWeaponId}，加入草稿）`, () => appendDraftStep({ actionId: "prep.switch" }), "secondary")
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
    const name = unitName(step.targetUnitId);
    return `攻击 ${name}（目标单位 ${step.targetUnitId}）`;
  }
  if (step.actionId === "combat.order") {
    return `执行订单 #${step.optionId}（令牌 ${step.optionVersion}）`;
  }
  if (step.actionId === "prep.switch") return "切换后备武器";
  return String(step.actionId ?? "未知步骤");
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
  root.appendChild(summary);

  root.appendChild(el("div", "group-label", "已编排步骤（按执行顺序）"));
  const steps = draft.steps ?? [];
  if (!steps.length) {
    root.appendChild(el("div", "muted", "空草稿：追加一个行动步骤后才可以确认，或直接取消。"));
  }
  steps.forEach((step, index) => {
    const row = el("div", "draft-step");
    const text = el("div", "draft-step-text");
    text.appendChild(el("b", "", `第 ${index + 1} 步`));
    text.appendChild(el("span", "", stepDescription(step)));
    row.appendChild(text);
    row.appendChild(
      button(`回退到此步前（保留 ${index} 步）`, () => rollbackDraft(index), "secondary small")
    );
    root.appendChild(row);
  });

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
  $("metaApi").textContent = apiVersion;
  $("metaSeed").textContent = seed == null ? "-" : String(seed);
}

function seatDisplayName(seat) {
  if (seat === "Player0") return "玩家一（P0）";
  if (seat === "Player1") return "玩家二（P1）";
  return String(seat);
}

function showNoticeForCurrentSurface(message) {
  if (state && !state.preparation) {
    setNotice(message);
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
    prepNotice = "";
    render();
    return result;
  }

  state = result.state;
  lastSeed = state.seed ?? lastSeed;
  prepEditing = {};
  prepNotice = "";
  draftActorId = null;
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
    card.appendChild(el("p", "", "选择种子并点击“新对局”：玩家一先完成三格编成，再把设备交给玩家二。"));
    wrap.appendChild(card);
    root.appendChild(wrap);
    return;
  }
  card.appendChild(el("span", "seat-badge", "玩家一阵容已锁定 · 仅交接设备"));
  card.appendChild(el("h2", "", "请把设备交给玩家二"));
  card.appendChild(
    el("p", "", "玩家一阵容目前在权威会话的私有分支里。玩家二接手前看不到玩家一角色、武器或后备信息。")
  );
  card.appendChild(
    el("p", "", "接下来由玩家二在看不到对手编成的情况下选择自己的三个角色、武器与格位。双方都锁定后，只翻开公开阵容。")
  );
  card.appendChild(button("我是玩家二，开始编成", resumeForPlayer1));
  wrap.appendChild(card);
  root.appendChild(wrap);
}

function ensurePrepEditing(slots, seatNumber) {
  for (const slot of slots) {
    if (slot.roleId || Object.prototype.hasOwnProperty.call(prepEditing, slot.slotIndex)) continue;
    prepEditing[slot.slotIndex] = {
      roleId: "",
      cell: seatNumber * 3 + slot.slotIndex + 1,
      currentWeaponId: "",
      reserveWeaponId: "",
    };
  }
}

function startEditingSlot(slot, seatNumber) {
  prepEditing[slot.slotIndex] = {
    roleId: slot.roleId ?? "",
    cell: slot.cell ?? seatNumber * 3 + slot.slotIndex + 1,
    currentWeaponId: slot.currentWeaponId ?? "",
    reserveWeaponId: slot.reserveWeaponId ?? "",
  };
  render();
}

function prepSelect(labelText, value, options, onChange, wide) {
  const label = el("label", wide ? "wide" : "");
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

async function savePrepSlot(slot, editor, view) {
  if (busy) return;
  if (!editor.roleId || !editor.cell || !editor.currentWeaponId || !editor.reserveWeaponId) {
    prepNotice = "保存前请补齐角色、格位、当前武器与后备武器。";
    render();
    return;
  }
  if (editor.currentWeaponId === editor.reserveWeaponId) {
    prepNotice = "当前武器与后备武器不能相同。";
    render();
    return;
  }
  await submitPreparation({
    operation: "SetSlot",
    revision: view.revision,
    slotIndex: slot.slotIndex,
    selection: {
      roleId: editor.roleId,
      cell: Number(editor.cell),
      currentWeaponId: editor.currentWeaponId,
      reserveWeaponId: editor.reserveWeaponId,
    },
  });
}

function buildDraftSlot(slot, seatNumber, prep, view) {
  const editor = prepEditing[slot.slotIndex];
  const card = el("div", "roster-slot " + (seatNumber === 0 ? "p0" : "p1"));
  const title = el("div", "slot-title");
  title.appendChild(el("b", "", `槽位 ${slot.slotIndex + 1}`));
  title.appendChild(el("span", "", `单位 #${seatNumber * 3 + slot.slotIndex + 1}`));
  card.appendChild(title);

  if (!editor && slot.roleId) {
    const saved = el("div", "slot-saved");
    saved.appendChild(el("div", "", ""));
    saved.lastChild.appendChild(el("strong", "", slot.roleName ?? slot.roleId));
    saved.appendChild(el("div", "", `格位 ${slot.cell}`));
    saved.appendChild(el("div", "", `当前：${slot.currentWeaponName ?? slot.currentWeaponId}`));
    const reserve = el("div", "private", `后备：${slot.reserveWeaponName ?? slot.reserveWeaponId}（仅本席可见）`);
    saved.appendChild(reserve);
    card.appendChild(saved);
    const controls = el("div", "slot-controls");
    controls.appendChild(button("修改此槽位", () => startEditingSlot(slot, seatNumber), "secondary small"));
    controls.appendChild(
      button(
        "清空",
        () => submitPreparation({ operation: "ClearSlot", revision: view.revision, slotIndex: slot.slotIndex }),
        "ghost small"
      )
    );
    card.appendChild(controls);
    return card;
  }

  if (!editor) return card;
  const role = (prep.roles ?? []).find((item) => item.id === editor.roleId) ?? null;
  const allowedWeapons = role
    ? (prep.weapons ?? []).filter((weapon) => (role.weaponCategories ?? []).includes(weapon.category))
    : [];
  const form = el("div", "slot-form");
  const roleOptions = [{ value: "", label: "选择角色" }].concat(
    (prep.roles ?? []).map((item) => ({ value: item.id, label: `${item.name}（${item.weaponCategories.join("/")}）` }))
  );
  form.appendChild(
    prepSelect(
      "角色",
      editor.roleId,
      roleOptions,
      (value) => {
        editor.roleId = value;
        const nextRole = (prep.roles ?? []).find((item) => item.id === value);
        const allowed = nextRole?.weaponCategories ?? [];
        if (!allowed.includes(editor.currentWeaponId)) editor.currentWeaponId = "";
        if (!allowed.includes(editor.reserveWeaponId)) editor.reserveWeaponId = "";
        if (editor.currentWeaponId && editor.currentWeaponId === editor.reserveWeaponId) editor.reserveWeaponId = "";
        render();
      },
      true
    )
  );
  form.appendChild(
    prepSelect(
      "格位",
      editor.cell,
      [1, 2, 3].map((offset) => ({ value: seatNumber * 3 + offset, label: `格位 ${seatNumber * 3 + offset}` })),
      (value) => {
        editor.cell = Number(value);
        render();
      }
    )
  );
  const weaponOptions = [{ value: "", label: role ? "选择武器" : "先选角色" }].concat(
    allowedWeapons.map((weapon) => ({ value: weapon.id, label: `${weapon.name}（${weapon.category}）` }))
  );
  const reserveOptions = weaponOptions.map((option) => ({
    ...option,
    disabled: option.value !== "" && option.value === editor.currentWeaponId,
  }));
  form.appendChild(
    prepSelect("当前武器", editor.currentWeaponId, weaponOptions, (value) => {
      editor.currentWeaponId = value;
      if (editor.reserveWeaponId === value) editor.reserveWeaponId = "";
      render();
    })
  );
  form.appendChild(
    prepSelect("后备武器（仅本席可见）", editor.reserveWeaponId, reserveOptions, (value) => {
      editor.reserveWeaponId = value;
      render();
    })
  );
  card.appendChild(form);
  const controls = el("div", "slot-controls");
  controls.appendChild(button("保存此槽位", () => savePrepSlot(slot, editor, view), "small"));
  if (slot.roleId) {
    controls.appendChild(
      button(
        "取消修改",
        () => {
          delete prepEditing[slot.slotIndex];
          prepNotice = "";
          render();
        },
        "secondary small"
      )
    );
  }
  card.appendChild(controls);
  return card;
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

  const head = el("div", "prep-head");
  const heading = el("div");
  heading.appendChild(el("h2", "", preparing ? `${seatDisplayName(seat)} · 编成` : "双方阵容已翻开"));
  heading.appendChild(
    el(
      "div",
      "prep-sub",
      preparing
        ? "选择该席位的三名角色，并各自指定格位、当前武器与后备武器。编成只在本席的私有准备分支中生效。"
        : "双方均已锁定。现在只显示公开阵容；后备武器不再显示。"
    )
  );
  head.appendChild(heading);
  const pills = el("div", "prep-pills");
  pills.appendChild(el("span", "prep-pill " + (view.player0Locked ? "on p0" : "p0"), `玩家一：${view.player0Locked ? "已锁定" : "未锁定"}`));
  pills.appendChild(el("span", "prep-pill " + (view.player1Locked ? "on p1" : "p1"), `玩家二：${view.player1Locked ? "已锁定" : "未锁定"}`));
  pills.appendChild(el("span", "prep-pill", `修订 ${view.revision}`));
  head.appendChild(pills);
  root.appendChild(head);

  if (prepNotice) root.appendChild(el("div", "prep-notice", prepNotice));

  if (preparing) {
    root.appendChild(
      el(
        "div",
        "prep-banner",
        seatNumber === 0
          ? "玩家一先编成。锁定后，界面会立即隐藏这套阵容并要求把设备交给玩家二；在你锁定前，玩家二不能编成。"
          : "玩家二正在编成。玩家一的角色、武器与后备不会出现在本屏；请先独立完成自己的三个槽位。"
      )
    );
    const slots = [...(view.draftSlots ?? [])].sort((a, b) => a.slotIndex - b.slotIndex);
    ensurePrepEditing(slots, seatNumber);
    const grid = el("div", "prep-grid");
    for (const slot of slots) grid.appendChild(buildDraftSlot(slot, seatNumber, prep, view));
    root.appendChild(grid);

    const complete = slots.length === 3 && slots.every((slot) => !!slot.roleId);
    const actions = el("div", "prep-actions");
    const lock = button(
      seatNumber === 0 ? "锁定玩家一阵容，交给玩家二" : "锁定玩家二阵容，翻开双方阵容",
      () => submitPreparation({ operation: "Lock", revision: view.revision }),
      "order"
    );
    lock.disabled = !complete;
    actions.appendChild(lock);
    actions.appendChild(
      el(
        "p",
        "hint",
        complete
          ? "三格均已保存。锁定后本席不能再改；双方锁定前不会开始战斗。"
          : "请先为三个槽位各保存一名角色；锁定按钮会在三格齐备后可用。"
      )
    );
    root.appendChild(actions);
    return;
  }

  if (stage === "Revealed") {
    root.appendChild(
      el(
        "div",
        "prep-banner warm",
        "请把设备交回玩家一。玩家一确认后，Authority 将一次性编译双方真实单位与六个角色域，再经普通意图开始战斗；编译前不会创建战斗会话。"
      )
    );
    for (const side of ["Player0", "Player1"]) {
      root.appendChild(el("h3", "reveal-seat-title " + (side === "Player0" ? "p0" : "p1"), `${seatDisplayName(side)} · 公开阵容`));
      const grid = el("div", "prep-grid");
      const slots = (view.revealedSlots ?? [])
        .filter((slot) => slot.seat === side)
        .sort((a, b) => a.slotIndex - b.slotIndex);
      for (const slot of slots) {
        const card = el("div", "reveal-card");
        card.appendChild(el("h4", "", slot.roleName ?? slot.roleId));
        card.appendChild(el("div", "", `槽位 ${slot.slotIndex + 1} · 单位 #${slot.unitId}`));
        card.appendChild(el("div", "", `格位 ${slot.cell}`));
        const weapon = el("div");
        weapon.appendChild(document.createTextNode("当前武器："));
        weapon.appendChild(el("strong", "", slot.currentWeaponName ?? slot.currentWeaponId));
        card.appendChild(weapon);
        grid.appendChild(card);
      }
      root.appendChild(grid);
    }
    const actions = el("div", "prep-actions");
    const start = button(
      "玩家一已确认 · 开始真实战斗",
      () => submitPreparation({ operation: "BeginBattle", revision: view.revision }),
      "order"
    );
    start.disabled = !view.canStartBattle;
    actions.appendChild(start);
    actions.appendChild(el("p", "hint", "S1-c 只到真实战斗第一屏；连续换座、完整动作面、时控与回放不在本次范围。"));
    root.appendChild(actions);
    return;
  }

  root.appendChild(el("div", "prep-notice", `未识别的准备阶段：${stage}`));
}

function renderEvents() {
  const root = $("events");
  root.replaceChildren();
  const events = [...(state.events ?? [])].reverse().slice(0, 80);
  if (!events.length) {
    root.appendChild(el("div", "muted", "尚无事件。"));
    return;
  }
  for (const event of events) {
    const row = el("div", "event" + (event.kind === "AssemblyChanged" ? " private" : ""));
    row.appendChild(el("span", "seq", `#${event.sequence}`));
    row.appendChild(el("span", "kind", EVENT_LABELS[event.kind] ?? event.kind));
    row.appendChild(el("span", "detail", formatEvent(event)));
    root.appendChild(row);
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
  $("prepRoot").classList.add("hidden");
  $("battleRoot").classList.remove("hidden");
  if (!state.draft) draftActorId = null;
  renderHeader();
  renderBanner();
  renderUnits();
  renderDomain();
  renderActions();
  renderDraft();
  renderEvents();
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
    prepNotice = "";
    draftActorId = null;
    setNotice("");
    render();
  } catch (error) {
    showNoticeForCurrentSurface("新对局失败：" + error.message);
  } finally {
    busy = false;
  }
}

async function boot() {
  $("newGameBtn").addEventListener("click", newGame);
  try {
    const metaResponse = await fetch(API.meta);
    if (metaResponse.ok) {
      const meta = await metaResponse.json();
      if (meta?.apiVersion) apiVersion = meta.apiVersion;
      $("metaApi").textContent = apiVersion;
    }
  } catch {
    // Non-fatal: state load below reports connectivity problems.
  }
  try {
    const response = await fetch(API.state);
    if (!response.ok) throw new Error("HTTP " + response.status);
    state = await response.json();
    render();
  } catch (error) {
    setNotice("无法加载对局状态：" + error.message);
  }
}

boot();
