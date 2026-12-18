"use strict";

const API = {
  meta: "/api/meta",
  state: "/api/state",
  newGame: "/api/new",
  intent: "/api/intent",
};

const UNIT_NAMES = { 1: "青衫客", 2: "玄衣客" };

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

let state = null;
let busy = false;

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

function submitPlan(steps) {
  return submitIntent({ kind: "SubmitPlan", plan: { steps } });
}

function ownUnit() {
  return state?.view?.ownUnits?.find((u) => u.unitId === 1) ?? null;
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
    left.appendChild(el("div", "unit-name", `${mine ? "你" : "对手"} · ${UNIT_NAMES[unit.unitId] ?? "单位 " + unit.unitId}`));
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
  const own = ownUnit();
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
  if (battle.pendingUnitId !== 1) {
    root.appendChild(el("div", "empty-note", "当前没有轮到你行动（等待读条或对手处理）。"));
    const group = el("div", "group");
    group.appendChild(button("推进时间（AdvanceTick）", () => submitIntent({ kind: "AdvanceTick" }), "secondary"));
    root.appendChild(group);
    return;
  }

  const enemies = battle.units.filter((u) => u.side !== "Player0" && !u.dead);
  const own = ownUnit();
  const ownDomain = own?.domain;
  const orderModules = new Set(
    (ownDomain?.modules ?? [])
      .filter((m) => m.kind === "Order" && m.installed && m.enabled)
      .map((m) => m.moduleId)
  );
  const feasibleOrders = (ownDomain?.readouts ?? []).filter((r) => r.feasible && orderModules.has(r.moduleId));

  root.appendChild(el("div", "group-label", "攻击（提交计划：combat.attack）"));
  const attackGroup = el("div", "group");
  if (!enemies.length) {
    attackGroup.appendChild(el("span", "muted", "没有可指定的存活敌方单位。"));
  }
  for (const enemy of enemies) {
    attackGroup.appendChild(
      button(`攻击 ${UNIT_NAMES[enemy.unitId] ?? "单位 " + enemy.unitId}（HP ${enemy.hp}/${enemy.maxHp}）`, () => {
        submitPlan([{ actionId: "combat.attack", targetUnitId: enemy.unitId }]);
      })
    );
  }
  root.appendChild(attackGroup);

  root.appendChild(el("div", "group-label", "订单行动（combat.order · 读数令牌）"));
  const orderGroup = el("div", "group");
  if (!feasibleOrders.length) {
    orderGroup.appendChild(el("span", "muted", "暂无可行订单读数（等生产器交付资源后再看）。"));
  }
  for (const readout of feasibleOrders) {
    orderGroup.appendChild(
      button(
        `执行订单 #${readout.moduleId}（总罐 ${readout.totalJars} · 预计成本 ${readout.plannerCost}）`,
        () => {
          submitPlan([
            {
              actionId: "combat.order",
              optionId: readout.moduleId,
              optionVersion: readout.token,
            },
          ]);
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
      button(`切换后备武器（${own.reserveWeaponId}）`, () => submitPlan([{ actionId: "prep.switch" }]), "secondary")
    );
  }
  misc.appendChild(button("空计划（跳过本次行动）", () => submitPlan([]), "ghost"));
  root.appendChild(misc);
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
  if (!state) return;
  renderHeader();
  renderBanner();
  renderUnits();
  renderDomain();
  renderActions();
  renderEvents();
}

async function newGame() {
  if (busy) return;
  const raw = $("seedInput").value.trim();
  let seed = null;
  if (raw !== "") {
    const parsed = Number(raw);
    if (!Number.isSafeInteger(parsed) || parsed < 0) {
      setNotice("种子必须是非负整数。");
      return;
    }
    seed = parsed;
  }
  busy = true;
  try {
    state = await requestJson(API.newGame, { seed });
    setNotice("");
    render();
  } catch (error) {
    setNotice("新对局失败：" + error.message);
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
      if (meta?.apiVersion) $("metaApi").textContent = meta.apiVersion;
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
