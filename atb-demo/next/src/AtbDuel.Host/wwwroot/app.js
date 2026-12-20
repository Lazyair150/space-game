"use strict";

const API = {
  meta: "/api/meta",
  state: "/api/state",
  newGame: "/api/new",
  intent: "/api/intent",
  draft: "/api/draft",
  preparation: "/api/preparation",
  replay: "/api/replay",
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
let prepEditing = {};
let orderTargets = {};
let skillTargets = {};
let replayDocument = null;

const EXECUTION_STATE_LABELS = ["已创建", "已锁罐", "就绪", "等待工作台", "作业中", "门控", "已交付", "已中止", "失败", "提交故障"];

function liquidLabel(value) {
  return value === 1 ? "阴液" : value === 2 ? "阳液" : "无液";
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
  DuplicateWeapon: "同一席不能重复使用武器",
  CellOutOfRange: "格位超出本席范围",
  CellOccupied: "格位已被本席其他单位占用",
  IncompleteRoster: "三个槽位都编成后才能锁定",
  StaleRevision: "编成状态已变化，请按最新显示重试",
  AlreadyConsumed: "编成已经用于本局，不能再修改",
  InvalidLoadout: "整备配置不合法：请检查各库条目、液性/形状、唯一槽位及难度=技能强度",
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
    showNoticeForCurrentSurface("已导出只读回放 JSON（仅查看，不含导入入口）。", false);
  } catch (error) {
    showNoticeForCurrentSurface("导出回放失败：" + error.message);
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
  if (event.kind === "OrderActionResolved") {
    const owner = state?.view?.ownUnits?.find((unit) => unit.unitId === event.unitId);
    const readout = owner?.domain?.readouts?.find((item) => item.moduleId === event.orderId);
    if (readout?.skill) parts.push(`技能 ${readout.skill.name}`);
    if (event.outcome && event.outcome !== "Delivered") parts.push("未产生技能效果");
  }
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
  appendProjectedDetails(root, own);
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
    const product = p.outputKind === 1 ? `形状罐 ${p.shape ?? "-"}` : "散装液";
    return `周期 ${p.intervalTicks} tick · 每周期产量 ${p.amountPerCycle} · 缓冲 ${p.buffered}/${p.bufferCapacity} · 已累计 ${p.elapsedTicks} tick · ${product} · 液性 ${liquidLabel(p.liquid)}`;
  }
  if (module.workbench) {
    const w = module.workbench;
    return `占槽 ${w.slot === 0 ? "主" : "副"} · 罐容量 ${w.jarCapacity} · 液容量 ${capacityLabel(w.liquidCapacity)} · 储液 ${liquidLabel(w.storedLiquidType)} ${w.storedLiquidCount} · 主形状 [${w.mainShapes.join(",")}] · 额外形状 [${w.extraShapes.join(",")}] · 可接受液 [${w.acceptedLiquids.map(liquidLabel).join(",")}] · 后端句柄 ${w.backendHandle ?? "-"}`;
  }
  if (module.order) {
    const o = module.order;
    const requirements = o.requirements.map((r) => `${r.shape}×${r.count}`).join("、");
    return `订单类型 ${o.type === 0 ? "A" : "B"} · 难度 ${o.difficulty} · 绑定技能 ${o.skillId ?? "-"} · 需求 ${requirements}`;
  }
  return "";
}

function appendProjectedDetails(root, own) {
  if (own?.currentWeapon) root.appendChild(el("div", "order-skill-line", `当前武器参数：${describeWeapon(own.currentWeapon)}`));
  if (own?.reserveWeapon) root.appendChild(el("div", "order-skill-line", `后备武器参数：${describeWeapon(own.reserveWeapon)}`));
  appendOntologyDetails(root, own);
  appendResourceWorldDetails(root, own);
}

const STATE_FACT_KINDS = { Exists: "存在", Frozen: "冻结", Dead: "死亡", Lost: "来源丢失" };
const REGISTRY_RECORD_KINDS = { Entity: "实体", ActionSlot: "行动槽", AbilitySource: "能力来源" };
const ABILITY_SOURCE_KINDS = { WeaponSkill: "武器技能", OrderSkill: "订单技能" };
const STATE_FACT_VISIBILITIES = { OwnerPrivate: "仅拥有者", Public: "公开" };

function appendOntologyDetails(root, own) {
  const facts = own?.domain?.stateFacts ?? [];
  const slots = own?.domain?.registeredSlots ?? [];
  if (!facts.length && !slots.length) return;
  const details = el("details", "detail-disclosure");
  details.appendChild(
    el("summary", "", `状态事实与来源登记（仅自己可见）· ${facts.length} 条事实 · ${slots.length} 个主体`)
  );
  const body = el("div", "detail-body");
  for (const fact of facts) {
    const kind = STATE_FACT_KINDS[fact.kind] ?? fact.kind;
    const visibility = STATE_FACT_VISIBILITIES[fact.visibility] ?? fact.visibility;
    body.appendChild(
      el(
        "div",
        "detail-line small",
        `事实 ${fact.subject} · ${kind} = ${fact.value ? "真" : "假"} · 来源 ${fact.source} · 原因 ${fact.reason} · rev ${fact.revision} · tick ${fact.tick} · ${visibility}`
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
        : "";
    body.appendChild(
      el(
        "div",
        "detail-line small",
        `登记 ${slot.subject} · ${kind} · 拥有者 ${slot.ownerSubject} · 注册者 ${slot.sourceId} · tick ${slot.tick} · ${visibility}${specific}`
      )
    );
  }
  details.appendChild(body);
  root.appendChild(details);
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
        `执行 ${execution.handle}${execution.executionId != null ? " → 订单 #" + execution.executionId : ""} · ${EXECUTION_STATE_LABELS[execution.state] ?? "状态#" + execution.state} · 阶段 ${execution.stageIndex + 1} ${execution.stageName}${execution.stageOk ? "（通过）" : "（未通过）"} · 交付 ${execution.deliveredJars}/${execution.totalJars} · 步数 ${execution.stepCount} · 事件 ${execution.eventCount} · 实际消耗 ${execution.actualCost}`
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
  if (!state.awaitingHuman) {
    root.appendChild(el("div", "empty-note", "手动时间：当前没有轮到你行动。点击下方「继续」只会显式推进一个世界 tick，不会自动跑时；读条完成后请等待手动操作。"));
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

  root.appendChild(el("div", "group-label", "武器主动技能（加入草稿：combat.skill）"));
  const skillGroup = el("div", "group");
  const skillCandidates = (state.availableActions ?? []).filter((c) => c.actionId === "combat.skill");
  if (!skillCandidates.length) {
    skillGroup.appendChild(
      el("span", "muted", "当前武器没有可施放的主动技能，或技能已用过 / 没有合法目标。")
    );
  }
  const skillsByEntry = new Map();
  for (const candidate of skillCandidates) {
    const key = candidate.skill?.skillId ?? "unknown";
    if (!skillsByEntry.has(key)) skillsByEntry.set(key, []);
    skillsByEntry.get(key).push(candidate);
  }
  for (const [key, candidates] of skillsByEntry) {
    const skill = candidates[0].skill;
    const card = el("div", "order-card skill-card");
    card.appendChild(el("div", "order-title", `武器技能 · ${skill?.name ?? "未命名"}`));
    card.appendChild(el("div", "order-skill-line", describeOrderSkill(skill)));
    card.appendChild(el("div", "skill-ready", "状态：可施放"));
    const targetless = candidates.find((c) => c.targetUnitId == null);
    if (targetless) {
      card.appendChild(el("div", "muted", "该技能由规则自动选择目标，无需在界面指定单位。"));
      card.appendChild(
        button(`施放武器技能：${skill?.name ?? "主动技能"}`, () => {
          appendDraftStep({ actionId: "combat.skill" });
        }, "skill")
      );
    } else {
      const ids = candidates.map((c) => c.targetUnitId).filter((id) => id != null);
      if (!ids.includes(Number(skillTargets[key]))) skillTargets[key] = ids[0];
      const select = el("select", "order-target skill-target");
      for (const id of ids) {
        const target = branchView.battle.units.find((u) => u.unitId === id);
        if (!target) continue;
        const option = el(
          "option",
          "",
          `单位 #${target.unitId} · ${target.roleName ?? "角色"}（HP ${target.hp}/${target.maxHp}）`
        );
        option.value = String(target.unitId);
        option.selected = Number(skillTargets[key]) === target.unitId;
        select.appendChild(option);
      }
      select.addEventListener("change", () => {
        skillTargets[key] = Number(select.value);
      });
      card.appendChild(select);
      card.appendChild(
        button(`施放武器技能：${skill?.name ?? "主动技能"}`, () => {
          appendDraftStep({ actionId: "combat.skill", targetUnitId: Number(skillTargets[key]) });
        }, "skill")
      );
    }
    skillGroup.appendChild(card);
  }
  root.appendChild(skillGroup);

  root.appendChild(el("div", "group-label", "订单行动（加入草稿：combat.order · 读数令牌）"));
  const orderGroup = el("div", "group");
  if (!feasibleOrders.length) {
    orderGroup.appendChild(el("span", "muted", "暂无可行订单读数（等生产器交付资源后再看）。"));
  }
  for (const readout of feasibleOrders) {
    const skill = readout.skill;
    const card = el("div", "order-card");
    card.appendChild(
      el("div", "order-title", `订单 #${readout.moduleId} · ${skill ? skill.name : "未绑定技能"}`)
    );
    card.appendChild(el("div", "order-skill-line", describeOrderSkill(skill)));
    const resourceLine = `总罐 ${readout.totalJars} · 预计成本 ${readout.plannerCost}`;
    const stepBase = {
      actionId: "combat.order",
      optionId: readout.moduleId,
      optionVersion: readout.token,
    };
    if (!skill) {
      card.appendChild(el("div", "muted", "该订单没有合法技能绑定，无法加入草稿。"));
    } else if (skill.targetMode === "Single") {
      const legalTargets = legalOrderTargets(branchView, own, skill);
      if (!legalTargets.length) {
        card.appendChild(el("div", "muted", "当前没有合法目标。"));
      } else {
        const selected = Number(orderTargets[readout.moduleId]);
        if (!legalTargets.some((target) => target.unitId === selected)) {
          orderTargets[readout.moduleId] = legalTargets[0].unitId;
        }
        const targetSelect = el("select", "order-target");
        for (const target of legalTargets) {
          const option = el(
            "option",
            "",
            `单位 #${target.unitId} · ${target.roleName ?? "角色"}（HP ${target.hp}/${target.maxHp}）`
          );
          option.value = String(target.unitId);
          option.selected = Number(orderTargets[readout.moduleId]) === target.unitId;
          targetSelect.appendChild(option);
        }
        targetSelect.addEventListener("change", () => {
          orderTargets[readout.moduleId] = Number(targetSelect.value);
        });
        card.appendChild(targetSelect);
        card.appendChild(el("div", "muted", `${resourceLine} · 射程 ${skill.range}（合法性由 Authority 判定）`));
        card.appendChild(
          button("加入草稿：执行订单", () => {
            appendDraftStep({ ...stepBase, targetUnitId: Number(orderTargets[readout.moduleId]) });
          }, "order")
        );
      }
    } else {
      card.appendChild(el("div", "muted", `${resourceLine} · 由技能规则自动选择目标`));
      card.appendChild(
        button("加入草稿：执行订单", () => appendDraftStep(stepBase), "order")
      );
    }
    orderGroup.appendChild(card);
  }
  root.appendChild(orderGroup);

  root.appendChild(el("div", "group-label", "整备与其他"));
  const misc = el("div", "group");
  const swapCandidates = (state.availableActions ?? []).filter((c) => c.actionId === "prep.swap");
  for (const candidate of swapCandidates) {
    if (candidate.targetUnitId == null) continue;
    misc.appendChild(
      button(`与 ${unitName(candidate.targetUnitId)}（单位 ${candidate.targetUnitId}）交换位置（prep.swap，加入草稿）`, () => {
        appendDraftStep({ actionId: "prep.swap", targetUnitId: candidate.targetUnitId });
      }, "secondary")
    );
  }
  const switchCandidate = (state.availableActions ?? []).find((c) => c.actionId === "prep.switch");
  if (switchCandidate && own?.reserveWeaponId) {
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
    if (step.targetUnitId == null) return "施放武器攻击（群体 / 随机，无需指定目标）";
    const name = unitName(step.targetUnitId);
    return `攻击 ${name}（目标单位 ${step.targetUnitId}）`;
  }
  if (step.actionId === "combat.skill") {
    if (step.targetUnitId == null) return "施放武器主动技能（无需指定目标）";
    return `施放武器主动技能 → ${unitName(step.targetUnitId)}（单位 ${step.targetUnitId}）`;
  }
  if (step.actionId === "combat.order") {
    const view = state.draft?.view ?? state.view;
    const own = state.draft ? draftOwnUnit(view) : ownUnit(view);
    const readout = own?.domain?.readouts?.find((item) => item.moduleId === step.optionId);
    const skillText = readout?.skill ? ` · ${readout.skill.name}` : "";
    const targetText = step.targetUnitId != null ? ` → ${unitName(step.targetUnitId)}（单位 ${step.targetUnitId}）` : "";
    return `执行订单 #${step.optionId}${skillText}${targetText}（令牌 ${step.optionVersion}）`;
  }
  if (step.actionId === "prep.switch") return "切换后备武器";
  if (step.actionId === "prep.swap") {
    return `与 ${unitName(step.targetUnitId)}（单位 ${step.targetUnitId}）交换位置`;
  }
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
    orderTargets = {};
    skillTargets = {};
    prepNotice = "";
    render();
    return result;
  }

  state = result.state;
  lastSeed = state.seed ?? lastSeed;
  prepEditing = {};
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
    el("p", "", "玩家一阵容与整备目前在权威会话的私有分支里。玩家二接手前看不到玩家一角色、武器、整备或后备信息。")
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

function prepResetLoadout(editor, role, prep) {
  const world = role?.world;
  const allowed = (prep.weapons ?? []).filter((weapon) => (role?.weaponCategories ?? []).includes(weapon.category));
  const def = role?.defaults;
  if (def?.currentWeaponId && allowed.some((weapon) => weapon.id === def.currentWeaponId)) editor.currentWeaponId = def.currentWeaponId;
  if (def?.reserveWeaponId && allowed.some((weapon) => weapon.id === def.reserveWeaponId) && def.reserveWeaponId !== editor.currentWeaponId) editor.reserveWeaponId = def.reserveWeaponId;
  if (!world) {
    editor.producers = [];
    editor.workbenches = [];
    editor.orders = [];
    return;
  }
  const defaultProducer = (prep.producers ?? []).find((item) => item.definitionId === def?.producerId) ?? world.producer;
  const defaultWorkbench = (prep.workbenches ?? []).find((item) => item.definitionId === def?.workbenchId) ?? world.workbench;
  const defaultOrder = (prep.orders ?? []).find((item) => item.definitionId === def?.orderId) ?? world.order;
  const producer = JSON.parse(JSON.stringify(defaultProducer));
  producer.liquid = role.liquid;
  producer.enabled = true;
  producer.key = "p1";
  const workbench = JSON.parse(JSON.stringify(defaultWorkbench));
  workbench.acceptedLiquids = [role.liquid];
  workbench.storedLiquidType = role.liquid;
  workbench.enabled = true;
  workbench.key = "w1";
  const order = JSON.parse(JSON.stringify(defaultOrder));
  order.requirements = (order.requirements ?? []).map((req) => ({ ...req, liquid: role.liquid }));
  order.enabled = true;
  order.key = "o1";
  editor.producers = [producer];
  editor.workbenches = [workbench];
  editor.orders = [order];
}

function prepEditorFromSlot(slot, role, seatNumber, prep, cellsPerSide) {
  const world = role?.world;
  const source = {
    producers: slot.producers ?? (world ? [world.producer] : []),
    workbenches: slot.workbenches ?? (world ? [world.workbench] : []),
    orders: slot.orders ?? (world ? [world.order] : []),
  };
  return {
    roleId: slot.roleId ?? "",
    cell: slot.cell ?? seatNumber * cellsPerSide + slot.slotIndex + 1,
    currentWeaponId: slot.currentWeaponId ?? role?.defaults?.currentWeaponId ?? "",
    reserveWeaponId: slot.reserveWeaponId ?? role?.defaults?.reserveWeaponId ?? "",
    producers: prepUnwrapSelections(source.producers, "p"),
    workbenches: prepUnwrapSelections(source.workbenches, "w"),
    orders: prepUnwrapSelections(source.orders, "o"),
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
  const role = (prep.roles ?? []).find((item) => item.id === slot.roleId) ?? null;
  prepEditing[slot.slotIndex] = prepEditorFromSlot(slot, role, seatNumber, prep, view.cellsPerSide);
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
    shape: item.outputKind === "Jar" ? prepShapeValue(item.shape) : null,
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

function prepOrderWire(item) {
  return {
    definitionId: item.definitionId,
    type: item.type,
    requirements: (item.requirements ?? []).map((req) => ({
      shape: prepShapeValue(req.shape ?? req.shapeId),
      liquid: req.liquid,
      count: req.count,
    })),
    difficulty: item.difficulty,
    skillId: item.skillId,
  };
}

async function savePrepSlot(slot, editor, view) {
  if (busy) return;
  const role = (state.preparation.roles ?? []).find((item) => item.id === editor.roleId);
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
  const producers = editor.producers.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: { ...prepProducerWire(item), liquid: role.liquid },
  }));
  const workbenches = editor.workbenches.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: prepWorkbenchWire({ ...item, storedLiquidType: role.liquid }),
  }));
  const orders = editor.orders.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: prepOrderWire({
      ...item,
      requirements: (item.requirements ?? []).map((req) => ({ ...req, liquid: role.liquid })),
    }),
  }));
  await submitPreparation({
    operation: "SetSlot",
    revision: view.revision,
    slotIndex: slot.slotIndex,
    selection: {
      roleId: editor.roleId,
      cell: Number(editor.cell),
      currentWeaponId: editor.currentWeaponId,
      reserveWeaponId: editor.reserveWeaponId,
      producers,
      workbenches,
      orders,
    },
  });
}

function prepEditorManagers(slot, editor, role) {
  const prep = state.preparation;
  const wrap = el("div", "loadout-stack");
  if (!role) {
    wrap.appendChild(el("div", "role-skill-hint", "选择角色后，将预填该角色的出厂默认整备；也可以从库覆盖或全部清空。"));
    return wrap;
  }
  const world = role.world;
  const liquid = role.liquid;
  const roleShape = prepShapeId(world.shape);

  // ── 生产器 ────────────────────────────────────────────────
  const prod = el("section", "loadout-section");
  const prodHead = el("div", "loadout-head");
  prodHead.appendChild(el("b", "", `生产器 · ${editor.producers.length}`));
  prodHead.appendChild(button("清空", () => { editor.producers = []; render(); }, "ghost small"));
  prod.appendChild(prodHead);
  prod.appendChild(el("div", "loadout-sub", `液性由角色出厂规则固定为${prepLiquidName(liquid)}；新实例从生产器库选取，可覆盖参数、暂停或删除。`));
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
    grid.appendChild(prepSelect("产物", item.outputKind, [{ value: "Liquid", label: "阴阳液" }, { value: "Jar", label: "形状罐" }], (value) => {
      item.outputKind = value;
      item.shape = value === "Jar" ? prepShapeValue(item.shape ?? roleShape) : null;
      render();
    }));
    if (item.outputKind === "Jar") {
      grid.appendChild(prepSelect("罐形状", prepShapeId(item.shape) || roleShape, (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), (value) => { item.shape = prepShapeValue(value); render(); }));
    }
    row.appendChild(grid);
    row.appendChild(el("div", "loadout-sub", `固定液性：${prepLiquidName(liquid)}`));
    row.appendChild(button("删除此生产器", () => { editor.producers.splice(editor.producers.indexOf(item), 1); render(); }, "ghost small"));
    prod.appendChild(row);
  }
  const usedProducers = new Set(editor.producers.map((item) => item.definitionId));
  const producerOptions = (prep.producers ?? []).map((item) => {
    const used = usedProducers.has(item.definitionId);
    return {
      value: item.definitionId,
      label: `${item.definitionId} · 周期${item.intervalTicks}/产${item.amountPerCycle}/缓冲${item.bufferCapacity}${used ? "（已选）" : ""}`,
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
      item.liquid = liquid;
      item.enabled = true;
      item.shape = item.outputKind === "Jar" ? prepShapeValue(prepShapeId(item.shape) || roleShape) : null;
      item.key = prepNextKey("p", editor.producers);
      editor.producers.push(item);
      prepNotice = "";
      render();
    }, producerOptions.every((option) => option.disabled)
  ));
  wrap.appendChild(prod);

  // ── 工作台 ────────────────────────────────────────────────
  const bench = el("section", "loadout-section");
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

  // ── 订单与技能 ───────────────────────────────────────────
  const order = el("section", "loadout-section");
  const orderHead = el("div", "loadout-head");
  orderHead.appendChild(el("b", "", `订单与技能 · ${editor.orders.length}`));
  orderHead.appendChild(button("清空", () => { editor.orders = []; render(); }, "ghost small"));
  order.appendChild(orderHead);
  order.appendChild(el("div", "loadout-sub", "订单绑定一个技能；难度由技能强度派生（难度 = Skill.Value），任一绑定订单 Delivered 才触发一次技能。同技能可被多订单共享。"));
  for (const item of editor.orders) {
    const row = el("div", "loadout-item");
    const rowHead = el("div", "loadout-item-head");
    rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
    rowHead.appendChild(el("span", "mono muted", item.definitionId));
    row.appendChild(rowHead);
    const grid = el("div", "loadout-fields");
    const skillOptions = (prep.skills ?? []).map((skill) => ({ value: skill.id, label: `${skill.name} · 强度 ${skill.value}` }));
    grid.appendChild(prepSelect("绑定技能", item.skillId ?? (prep.skills ?? [])[0]?.id ?? "", skillOptions, (value) => {
      item.skillId = value;
      item.difficulty = prepSkill(prep, value)?.value ?? 0;
      render();
    }));
    grid.appendChild(prepSelect("订单类型", item.type, [{ value: "A", label: "A 型" }, { value: "B", label: "B 型" }], (value) => { item.type = value; render(); }));
    row.appendChild(grid);
    const selectedSkill = prepSkill(prep, item.skillId);
    row.appendChild(el("div", "loadout-sub", `难度 ${item.difficulty} = 技能强度 ${selectedSkill?.value ?? "?"}（保存时由 Authority 再校验）；需求液性固定为${prepLiquidName(liquid)}。`));
    for (const req of item.requirements ?? []) {
      const reqRow = el("div", "requirement-row");
      reqRow.appendChild(prepSelect("需求形状", prepShapeId(req.shape ?? req.shapeId), (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), (value) => { req.shape = prepShapeValue(value); render(); }));
      reqRow.appendChild(prepNumber("数量", req.count, (value) => { req.count = value; }, 1));
      reqRow.appendChild(button("移除", () => {
        if ((item.requirements ?? []).length <= 1) { prepNotice = "订单至少保留一条资源需求。"; render(); return; }
        item.requirements.splice(item.requirements.indexOf(req), 1); render();
      }, "ghost small"));
      row.appendChild(reqRow);
    }
    row.appendChild(button("＋ 添加需求", () => {
      const used = (item.requirements ?? []).map((req) => prepShapeId(req.shape ?? req.shapeId));
      const nextShape = (prep.shapes ?? []).find((shape) => !used.includes(shape.id));
      if (!nextShape) { prepNotice = "五行形状均已有需求，不能重复添加；可修改现有需求的数量。"; render(); return; }
      item.requirements.push({ shape: prepShapeValue(nextShape.id), liquid, count: 1 });
      render();
    }, "secondary small"));
    row.appendChild(button("删除此订单", () => { editor.orders.splice(editor.orders.indexOf(item), 1); render(); }, "ghost small"));
    order.appendChild(row);
  }
  const usedOrders = new Set(editor.orders.map((item) => item.definitionId));
  const orderOptions = (prep.orders ?? []).map((item) => {
      const skill = prepSkill(prep, item.skillId);
      const used = usedOrders.has(item.definitionId);
      return { value: item.definitionId, label: `${item.definitionId} · ${item.type}型 · ${skill?.name ?? "未绑定"}（强度 ${skill?.value ?? "?"}）${used ? "（已选）" : ""}`, disabled: used };
    });
  order.appendChild(prepLibraryAdd(
    prep, "订单/技能库", orderOptions,
    "＋ 从订单库添加", (definitionId) => {
      const source = (prep.orders ?? []).find((item) => item.definitionId === definitionId);
      if (!source) return;
      if (usedOrders.has(definitionId)) { prepNotice = "同一角色每个订单库模板至多安装一个实例；可改选其他订单或共享同一技能的多个不同订单。"; render(); return; }
      const item = JSON.parse(JSON.stringify(source));
      item.skillId = prepSkill(prep, item.skillId)?.id ?? (prep.skills ?? [])[0]?.id ?? null;
      item.difficulty = prepSkill(prep, item.skillId)?.value ?? 0;
      item.requirements = (item.requirements ?? []).map((req) => ({ ...req, liquid }));
      item.key = prepNextKey("o", editor.orders);
      editor.orders.push(item);
      prepNotice = "";
      render();
    }, orderOptions.every((option) => option.disabled)
  ));
  if (editor.orders.length === 0) order.appendChild(el("div", "loadout-empty", "未配置订单：该角色不会获得订单技能。"));
  wrap.appendChild(order);
  return wrap;
}

function prepLoadoutSummary(prep, slot) {
  const producers = slot.producers ?? [];
  const benches = slot.workbenches ?? [];
  const orders = slot.orders ?? [];
  const parts = [`生产器 ${producers.length}`, `工作台 ${benches.length}`, `订单 ${orders.length}`];
  const line = `整备：${parts.join(" · ")}`;
  const detail = producers.map((item) => item.definition?.definitionId).concat(benches.map((item) => item.definition?.definitionId)).concat(orders.map((item) => item.definition?.definitionId)).filter(Boolean);
  return { line, detail };
}

function buildDraftSlot(slot, seatNumber, prep, view) {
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
    saved.appendChild(el("div", "", `格位 ${slot.cell}`));
    saved.appendChild(el("div", "", `当前：${slot.currentWeaponName ?? slot.currentWeaponId}`));
    saved.appendChild(el("div", "private", `后备：${slot.reserveWeaponName ?? slot.reserveWeaponId}（仅本席可见）`));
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
  const roleOptions = [{ value: "", label: "选择角色" }].concat(
    (prep.roles ?? []).map((item) => ({
      value: item.id,
      label: `${item.name} · ${prepLiquidName(item.liquid)} / ${prepShapeName(prep, item.world?.shape)}（${(item.weaponCategories ?? []).join("/")}）`,
    }))
  );
  form.appendChild(prepSelect("角色（出厂模板）", editor.roleId, roleOptions, (value) => {
    editor.roleId = value;
    const nextRole = (prep.roles ?? []).find((item) => item.id === value);
    const allowed = (nextRole?.weaponCategories ?? []);
    if (!allowed.includes(editor.currentWeaponId)) editor.currentWeaponId = "";
    if (!allowed.includes(editor.reserveWeaponId)) editor.reserveWeaponId = "";
    prepResetLoadout(editor, nextRole, prep);
    if (nextRole && !editor.currentWeaponId) {
      const defaultCurrent = nextRole.defaults?.currentWeaponId;
      editor.currentWeaponId = allowed.includes(defaultCurrent) ? defaultCurrent : (prep.weapons.find((weapon) => weapon.category === allowed[0])?.id ?? "");
    }
    if (nextRole && !editor.reserveWeaponId) {
      const defaultReserve = nextRole.defaults?.reserveWeaponId;
      editor.reserveWeaponId = allowed.includes(defaultReserve) && defaultReserve !== editor.currentWeaponId ? defaultReserve : (prep.weapons.find((weapon) => weapon.category === allowed[0] && weapon.id !== editor.currentWeaponId)?.id ?? "");
    }
    prepNotice = "";
    render();
  }, true));
  if (role) {
    form.appendChild(el("div", "role-skill-hint", `角色世界本体：液性 ${prepLiquidName(role.liquid)} · 形状 ${prepShapeName(prep, role.world?.shape)} · 资源区初容 ${role.world?.resourceZoneInitialCapacity ?? "?"}。已预填出厂默认整备，可逐项覆盖。`));
  }
  const cellOptions = [];
  for (let offset = 1; offset <= view.cellsPerSide; offset++) {
    cellOptions.push({ value: seatNumber * view.cellsPerSide + offset, label: `格位 ${seatNumber * view.cellsPerSide + offset}（本席第 ${offset} 格）` });
  }
  form.appendChild(prepSelect("格位", editor.cell, cellOptions, (value) => { editor.cell = Number(value); render(); }));
  const weaponOptions = [{ value: "", label: role ? "选择武器" : "先选角色" }].concat(allowedWeapons.map((weapon) => ({ value: weapon.id, label: `${weapon.name}（${weapon.category}）` })));
  const reserveOptions = weaponOptions.map((option) => ({ ...option, disabled: option.value !== "" && option.value === editor.currentWeaponId }));
  form.appendChild(prepSelect("当前武器", editor.currentWeaponId, weaponOptions, (value) => { editor.currentWeaponId = value; if (editor.reserveWeaponId === value) editor.reserveWeaponId = ""; render(); }));
  form.appendChild(prepSelect("后备武器（仅本席可见）", editor.reserveWeaponId, reserveOptions, (value) => { editor.reserveWeaponId = value; render(); }));
  card.appendChild(form);
  card.appendChild(prepEditorManagers(slot, editor, role));
  const controls = el("div", "slot-controls");
  controls.appendChild(button("保存此槽位", () => savePrepSlot(slot, editor, view), "small"));
  if (role) {
    controls.appendChild(button("恢复出厂默认整备", () => {
      prepResetLoadout(editor, role, prep);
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
      ? `上场 1..${maxUnits} 人可独立选择；每名角色是一个独立 v3 世界。选角色即预填默认整备，也可以从生产器、工作台、订单/技能库覆盖或清空。`
      : "双方均已锁定并公开阵容。后备武器与私有编成不再显示；整备已冻结并编译进真实战斗。"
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
      : `玩家二独立编成，玩家一的角色、武器、整备与后备不会出现在本屏。当前上场 ${count} / ${maxUnits}。`));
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
    const grid = el("div", "prep-grid");
    for (const slot of slots) grid.appendChild(buildDraftSlot(slot, seatNumber, prep, view));
    root.appendChild(grid);

    const actions = el("div", "prep-actions");
    const lock = button(
      seatNumber === 0 ? "锁定玩家一阵容，交给玩家二" : "锁定玩家二阵容，翻开双方阵容",
      () => submitPreparation({ operation: "Lock", revision: view.revision }), "order"
    );
    lock.disabled = count < 1 || count > maxUnits;
    actions.appendChild(lock);
    actions.appendChild(el("p", "hint", count < 1
      ? "请至少保存一名角色；空槽位可以不使用。"
      : `已保存 ${count} 名角色；锁定后本席已保存的整备一并冻结，空槽位不产生单位。双方锁定前不会开始战斗。`));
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
  renderHeader();
  renderBanner();
  renderUnits();
  renderDomain();
  renderActions();
  renderDraft();
  renderEvents();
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
    const side = unit.side === "Player0" ? "玩家一" : "对手";
    const weapon = unit.currentWeaponId ?? "无";
    units.appendChild(
      el("div", "detail-line", `${side} · 单位 #${unit.unitId} · 角色 ${unit.roleName ?? ROLE_NAMES[unit.roleId] ?? unit.roleId ?? "-"} · 格 ${unit.cell} · HP ${unit.hp}/${unit.maxHp} · 进度 ${unit.progress}/${unit.readinessThreshold ?? "?"} · 武器 ${weapon}${unit.dead ? " · 已倒下" : ""}`)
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

async function boot() {
  $("newGameBtn").addEventListener("click", newGame);
  $("replayBtn").addEventListener("click", openReplayDialog);
  $("exportReplayBtn").addEventListener("click", exportReadOnlyReplay);
  $("exportReplayFromDialog").addEventListener("click", exportReadOnlyReplay);
  $("closeReplayBtn").addEventListener("click", () => $("replayDialog").close());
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
