import { describeWeaponSemantics, formatDamageOutcomes } from "../core/combat-semantics.js";
// Domain projection feature. It receives read-only state access and shared render primitives;
// it owns the domain-specific projection and formatting functions.
export function createDomainFeature(dependencies) {
  const { $, button, capacityLabel, el, EXECUTION_STATE_LABELS, focusEventRow, getState, htmlEscape, liquidLabel, MODULE_KINDS, orderStageLabel, prepChannelName, prepShapeId, producerOutputLabel, weaponName, eventLabels } = dependencies;

const eventTimeline = {
  query: "",
  category: "all",
  followLatest: true,
};

const EVENT_TONES = {
  ActionStepExecuted: "action", ActionSkipped: "skip", DamageDealt: "damage",
  Healed: "heal", UnitDied: "death", WeaponSwitched: "weapon",
  WeaponConsumed: "weapon", OrderActionResolved: "order",
  OrderStageReached: "order-stage", AssemblyChanged: "private",
  TickAdvanced: "tick", GameEnded: "end",
};

const EVENT_CATEGORY_KINDS = {
  combat: new Set([
    "ActionConsumed", "ActionStepExecuted", "ActionSkipped", "DamageDealt", "Healed",
    "UnitDied", "UnitsSwapped", "UnitMoved", "UnitAdvanced", "WeaponSwitched", "WeaponConsumed",
  ]),
  orders: new Set([
    "OrderActionResolved", "OrderStageReached", "AssemblyChanged",
    "ProducerDeliveryBlocked", "WorkbenchRuntimeBlocked",
  ]),
};

function eventCategory(kind) {
  if (EVENT_CATEGORY_KINDS.combat.has(kind)) return "combat";
  if (EVENT_CATEGORY_KINDS.orders.has(kind)) return "orders";
  return "system";
}

function setEventQuery(value) { eventTimeline.query = value ?? ""; }
function setEventCategory(value) { eventTimeline.category = value ?? "all"; }
function setEventFollowLatest(value) { eventTimeline.followLatest = Boolean(value); }
function resetEventFilters() {
  eventTimeline.query = "";
  eventTimeline.category = "all";
}

function ownUnit(view = getState()?.view, unitId = null) {
  const units = view?.ownUnits ?? [];
  if (unitId != null) return units.find((u) => u.unitId === unitId) ?? null;
  const pending = units.find((u) => u.unitId === view?.battle?.pendingUnitId);
  return pending ?? units.find((u) => !u.dead) ?? units[0] ?? null;
}

function unitName(unitId) {
  const unit = (getState()?.view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  return unit?.roleName ?? (unit?.roleId ? `角色原型 ${unit.roleId}` : "未命名角色");
}

function unitRef(unitId) {
  const unit = (getState()?.view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  return `${unit?.roleName ?? (unit?.roleId ? `角色原型 ${unit.roleId}` : "单位")} · 单位号 ${unitId}`;
}

function formatDamageDetail(detail) {
  if (!detail || detail === "none") return detail || "—";
  return detail.split(";").map((part) => {
    const [channel, absorb, overflow, broke] = part.split(":");
    return `${prepChannelName(channel === "direct" ? "" : channel) || "直连"}:吸甲${absorb}/溢出${overflow}${broke === "1" ? "/破甲" : ""}`;
  }).join("；");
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
    parts.push(`结果 ${event.outcome}`);
  }
  if (event.kind === "DamageDealt") {
    const structured = formatDamageOutcomes(event.damageOutcomes);
    if (structured) parts.push(`逐通道结算 ${structured}`);
    else if (event.detail) parts.push(`承伤（兼容摘要）${formatDamageDetail(event.detail)}`);
  }
  if (event.orderId != null) parts.push(`订单 #${event.orderId}`);
  if (event.kind === "OrderActionResolved") {
    const owner = getState()?.view?.ownUnits?.find((unit) => unit.unitId === event.unitId);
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
  if (event.kind === "OrderActionResolved" && event.detail) {
    const failureLabels = {
      NotFeasible: "当前资源条件不可行",
      ReadoutStale: "订单读数已过期",
      ReadoutRequired: "缺少有效订单读数",
      Unavailable: "订单当前不可用",
      NotFound: "订单模块不存在",
      CharacterDomainUnavailable: "角色资源域不可用",
    };
    parts.push("执行原因 " + (failureLabels[event.detail] ?? event.detail));
  } else if (event.detail && event.kind !== "ActionStepExecuted") {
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
    ...(domain
      ? [
          ["域身份", `DomainId ${domain.domainId}（与单位身份对齐）`],
          ["装配版本", String(domain.assemblyVersion)],
          ["域内世界 tick", String(domain.lastWorldTick)],
          ["后端版本", String(domain.backendVersion)],
          ["冻结", domain.frozen ? `是（${domain.frozenReason ?? "-"}）` : "否"],
        ]
      : [["资源系统", "未启用（该角色没有资源域）"]]),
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

  appendSkillSlotSummary(root, own);
  appendSkillInstanceCatalog(root, own);
  if (domain) {
    if (domain.world) {
      root.appendChild(el("div", "group-label", "四区资源流动 · 每只罐的身份 / 形状 / 液性"));
      appendResourceFlowBoard(root, domain.world);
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
    appendOrderStageSummary(root, domain);
  }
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

function describeDamagePanel(weapon) {
  const components = weapon?.damagePanel ?? [];
  return components.length
    ? components.map((component) => `${prepChannelName(component.channel)} ${component.amount}`).join(" + ")
    : "未提供伤害面板";
}

function describeWeapon(weapon) {
  const mode = weapon.targetMode === "Group"
    ? `至多 ${weapon.maxTargets} 个目标`
    : weapon.targetMode === "Random"
      ? `随机 ${weapon.maxTargets} 个目标`
      : "单个目标";
  return `${weapon.id} · 类别 ${weapon.categoryId} · 伤害面板 ${describeDamagePanel(weapon)} · ${describeWeaponSemantics(weapon)} · 射速修正 ${weapon.tickModifier} · 射程 ${weapon.range} · ${mode}`;
}

function describeModuleParameters(module) {
  if (module.producer) {
    const p = module.producer;
    const product = p.outputKind === 1 || p.outputKind === 2 ? `${producerOutputLabel(p.outputKind)} ${p.shape ?? "-"}` : producerOutputLabel(p.outputKind);
    const blocked = module.runtimeBlockReason ? ` · 运行受阻：${module.runtimeBlockReason}` : "";
    return `周期 ${p.intervalTicks} tick · 每周期产量 ${p.amountPerCycle} · 缓冲 ${p.buffered}/${p.bufferCapacity} · 已累计 ${p.elapsedTicks} tick · ${product} · 液性 ${liquidLabel(p.liquid)}${blocked}`;
  }
  if (module.workbench) {
    const w = module.workbench;
    const blocked = module.runtimeBlockReason ? ` · 运行受阻：${module.runtimeBlockReason}` : "";
    return `占槽 ${w.slot === 0 ? "主" : "副"} · 罐容量 ${w.jarCapacity} · 液容量 ${capacityLabel(w.liquidCapacity)} · 储液 ${liquidLabel(w.storedLiquidType)} ${w.storedLiquidCount} · 主形状 [${w.mainShapes.join(",")}] · 额外形状 [${w.extraShapes.join(",")}] · 可接受液 [${w.acceptedLiquids.map(liquidLabel).join(",")}] · 后端句柄 ${w.backendHandle ?? "-"}${blocked}`;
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
  appendExpectedResources(root, own?.domain?.readouts ?? []);
}

// 期望资源是领域监视器给出的只读预测，不属于已提交库存；与当前资源读数分开展示。
function appendExpectedResources(root, readouts) {
  for (const readout of readouts ?? []) {
    const expected = readout.expectedResource;
    if (!expected) continue;

    const details = el("details", "detail-disclosure expected-resource-disclosure");
    details.appendChild(el(
      "summary",
      "",
      `订单 #${readout.moduleId} 执行一次的资源预测 · 当前罐 ${expected.jarCount ?? 0}/${capacityLabel(expected.jarCapacity)} · 后端版本 v${expected.currentBackendVersion ?? 0} · 会话修订 ${expected.sessionRevision ?? 0}`
    ));

    const body = el("div", "detail-body");
    body.appendChild(el(
      "div",
      "detail-line",
      `订单未来液性增量 · 预计消耗 ${expected.liquidConsumed ?? 0} · 预计回收 ${expected.liquidRecovered ?? 0} · 预计转移 ${expected.liquidTransferred ?? 0}（预测值，不代表已提交库存）`
    ));
    body.appendChild(el("div", "detail-line small", "以下为预测基准的当前库存快照，执行后读数会重新计算："));
    for (const stock of expected.liquidStocks ?? []) {
      body.appendChild(el(
        "div",
        "detail-line small",
        `当前散装液 ${liquidLabel(stock.liquid)} · 存量 ${stock.count} · 可用 ${stock.availableCount}`
      ));
    }
    details.appendChild(body);
    root.appendChild(details);
  }
}

const STATE_FACT_KINDS = { Exists: "存在", Frozen: "冻结", Dead: "死亡", Lost: "来源丢失", OrderStage: "订单阶段" };
const REGISTRY_RECORD_KINDS = { Entity: "实体", ActionSlot: "行动槽", AbilitySource: "能力来源", OrderExecution: "订单实例" };
const DOMAIN_EVENT_KINDS = {
  ProducerProduced: "生产者产出",
  ResourceDelivered: "资源交付",
  ProducerDeliveryBlocked: "交付受阻",
  WorkbenchRuntimeBlocked: "工作台运行受阻",
  OrderMonitorRefreshed: "订单读数刷新",
  OrderStageTransitioned: "订单阶段迁移",
  OrderMacroCompleted: "订单宏完成",
  AssemblyChanged: "装配变更",
  DomainFrozen: "域冻结",
  ResourceTransferred: "资源转移",
};
const ABILITY_SOURCE_KINDS = { WeaponSkill: "武器技能", OrderSkill: "订单技能" };
const STATE_FACT_VISIBILITIES = { OwnerPrivate: "仅拥有者", Public: "公开" };

function appendCauseReference(root, sequence) {
  if (sequence == null) return;
  const link = button("定位起因事件 #" + sequence, () => focusEventRow(sequence), "cause-link");
  link.dataset.causeSequence = String(sequence);
  root.appendChild(link);
}

function appendOntologyDetails(root, own) {
  const facts = own?.domain?.stateFacts ?? [];
  const slots = own?.domain?.registeredSlots ?? [];
  const domainEvents = own?.domain?.domainEvents ?? [];
  if (!facts.length && !slots.length && !domainEvents.length) return;

  const details = el("details", "detail-disclosure ontology-disclosure");
  details.appendChild(el(
    "summary",
    "",
    "状态与因果（仅拥有者可见）· " + facts.length + " 项事实 · " + slots.length + " 项来源登记 · " + domainEvents.length + " 条领域事件"
  ));
  const body = el("div", "detail-body ontology-body");
  body.appendChild(el(
    "p",
    "ontology-intro",
    "这里记录的是拥有者域内的状态事实、能力来源与领域事件。每条事实分别说明当前状态、来源与成立原因；起因链接会定位到同一视角可见的事件，不通过序号缺口推断隐藏信息。"
  ));

  if (facts.length) {
    const section = el("section", "ontology-section");
    section.appendChild(el("h4", "ontology-section-title", "状态事实"));
    for (const fact of facts) {
      const kind = STATE_FACT_KINDS[fact.kind] ?? fact.kind;
      const visibility = STATE_FACT_VISIBILITIES[fact.visibility] ?? fact.visibility;
      const card = el("article", "ontology-card");
      const head = el("div", "ontology-card-head");
      head.appendChild(el("strong", "", kind));
      head.appendChild(el("span", "ontology-subject", fact.subject));
      head.appendChild(el("span", "badge " + (fact.visibility === "OwnerPrivate" ? "owner-only" : "success"), visibility));
      card.appendChild(head);

      const value = fact.kind === "OrderStage"
        ? "阶段 " + orderStageLabel(fact.stage) + " · 第 " + ((fact.stageIndex ?? 0) + 1) + " 阶段 " + (fact.stageName ?? "-") + (fact.stageOk ? "（通过）" : "（未通过）") + " · 调度步 " + (fact.schedulerTick ?? "-")
        : fact.value ? "当前成立" : "当前不成立";
      card.appendChild(el("div", "ontology-value", value));

      const provenance = el("div", "ontology-provenance");
      for (const [label, detail] of [
        ["事实来源", fact.source],
        ["成立原因", fact.reason],
        ["状态坐标", `修订 rev ${fact.revision} · tick ${fact.tick}`],
      ]) {
        const item = el("div", "ontology-provenance-item");
        item.appendChild(el("span", "ontology-provenance-label", label));
        item.appendChild(el("span", "ontology-provenance-value", detail ?? "—"));
        provenance.appendChild(item);
      }
      const cause = el("div", "ontology-provenance-item ontology-cause");
      cause.appendChild(el("span", "ontology-provenance-label", "上游因果"));
      if (fact.causeSequence != null) appendCauseReference(cause, fact.causeSequence);
      else cause.appendChild(el("span", "ontology-provenance-value", "未关联领域事件"));
      provenance.appendChild(cause);
      card.appendChild(provenance);
      section.appendChild(card);
    }
    body.appendChild(section);
  }

  if (slots.length) {
    const section = el("section", "ontology-section");
    section.appendChild(el("h4", "ontology-section-title", "实体与能力来源"));
    for (const slot of slots) {
      const kind = REGISTRY_RECORD_KINDS[slot.kind] ?? slot.kind;
      const visibility = STATE_FACT_VISIBILITIES[slot.visibility] ?? slot.visibility;
      let specific = "实体身份登记";
      if (slot.kind === "ActionSlot") specific = "行动槽 " + slot.actionSlot;
      else if (slot.kind === "AbilitySource") {
        specific = "能力来源 " + (ABILITY_SOURCE_KINDS[slot.sourceKind] ?? slot.sourceKind)
          + (slot.weaponOrdinal != null ? " · 武器序号 " + slot.weaponOrdinal : "")
          + (slot.orderId != null ? " · 订单 #" + slot.orderId : "");
      } else if (slot.kind === "OrderExecution") specific = "订单实例 #" + (slot.orderId ?? "-");

      const card = el("article", "ontology-card");
      const head = el("div", "ontology-card-head");
      head.appendChild(el("strong", "", kind));
      head.appendChild(el("span", "ontology-subject", slot.subject));
      head.appendChild(el("span", "badge " + (slot.visibility === "OwnerPrivate" ? "owner-only" : "success"), visibility));
      card.appendChild(head);
      card.appendChild(el("div", "ontology-value", specific));
      const provenance = el("div", "ontology-provenance");
      for (const [label, detail] of [
        ["归属主体", slot.ownerSubject],
        ["登记来源", slot.sourceId],
        ["登记 tick", slot.tick],
      ]) {
        const item = el("div", "ontology-provenance-item");
        item.appendChild(el("span", "ontology-provenance-label", label));
        item.appendChild(el("span", "ontology-provenance-value", detail ?? "—"));
        provenance.appendChild(item);
      }
      card.appendChild(provenance);
      section.appendChild(card);
    }
    body.appendChild(section);
  }

  if (domainEvents.length) {
    const section = el("section", "ontology-section ontology-event-timeline");
    section.appendChild(el("h4", "ontology-section-title", "领域事件 · 按发生顺序"));
    for (const domainEvent of domainEvents.slice(-60)) {
      const kind = DOMAIN_EVENT_KINDS[domainEvent.kind] ?? domainEvent.kind;
      const extra = [];
      if (domainEvent.moduleId != null) extra.push("模块 #" + domainEvent.moduleId);
      if (domainEvent.kind === "ResourceTransferred") {
        const direction = domainEvent.transferDirection === "Incoming" ? "转入自" : "转出至";
        if (domainEvent.counterpartDomainId != null) extra.push(direction + "域 #" + domainEvent.counterpartDomainId);
        if (domainEvent.amount != null) extra.push("跨域罐数 " + domainEvent.amount);
      } else if (domainEvent.amount != null) extra.push("数量 " + domainEvent.amount);
      if (domainEvent.buffered != null) extra.push("缓冲 " + domainEvent.buffered);
      if (domainEvent.shape) extra.push("形状 " + domainEvent.shape);
      if (domainEvent.liquid != null) extra.push("液性 " + liquidLabel(domainEvent.liquid));
      if (domainEvent.state) extra.push("阶段状态 " + orderStageLabel(domainEvent.state));
      if (domainEvent.stageName != null) extra.push("第 " + ((domainEvent.stageIndex ?? 0) + 1) + " 阶段 " + domainEvent.stageName + (domainEvent.stageOk ? "（通过）" : "（未通过）"));
      if (domainEvent.schedulerTick != null) extra.push("调度步 " + domainEvent.schedulerTick);
      if (domainEvent.deliveredJars != null && domainEvent.totalJars != null) extra.push("交付 " + domainEvent.deliveredJars + "/" + domainEvent.totalJars);
      if (domainEvent.feasible != null) extra.push(domainEvent.feasible ? "可执行" : "不可执行" + (domainEvent.errorCode ? " · " + domainEvent.errorCode : ""));
      if (domainEvent.assemblyVersion != null) extra.push("装配版本 " + domainEvent.assemblyVersion);
      if (domainEvent.detail) extra.push(domainEvent.kind === "ResourceDelivered" ? producerOutputLabel(domainEvent.detail) : domainEvent.detail);

      const card = el("article", "ontology-card ontology-event-card");
      const head = el("div", "ontology-card-head");
      head.appendChild(el("strong", "", kind));
      head.appendChild(el("span", "ontology-subject", "事件 #" + domainEvent.sequence));
      card.appendChild(head);
      if (extra.length) card.appendChild(el("div", "ontology-value", extra.join(" · ")));
      const meta = el("div", "ontology-meta");
      if (domainEvent.tick != null) meta.appendChild(el("span", "", "tick " + domainEvent.tick));
      appendCauseReference(meta, domainEvent.causeSequence);
      card.appendChild(meta);
      section.appendChild(card);
    }
    body.appendChild(section);
  }

  details.appendChild(body);
  root.appendChild(details);
}
const RESOURCE_ZONE_LABELS = ["资源区", "主工作台", "副工作台", "订单区"];
// 形状身份通过符号表达，不为每种元素另建颜色体系。
// 统一使用暖色强调令牌，使资源视觉保持在全站设计语言之内。
const RESOURCE_SHAPE_VISUALS = {
  "木": { symbol: "◆", color: "var(--accent)" },
  "火": { symbol: "▲", color: "var(--accent)" },
  "土": { symbol: "■", color: "var(--accent)" },
  "金": { symbol: "✦", color: "var(--accent)" },
  "水": { symbol: "●", color: "var(--accent)" },
};
const RESOURCE_SHAPE_VISUALS_BY_ID = {
  wood: { symbol: "◆", color: "var(--accent)" },
  fire: { symbol: "▲", color: "var(--accent)" },
  earth: { symbol: "■", color: "var(--accent)" },
  metal: { symbol: "✦", color: "var(--accent)" },
  water: { symbol: "●", color: "var(--accent)" },
};

function resourceZoneLabel(zone) {
  return RESOURCE_ZONE_LABELS[zone] ?? `区 #${zone}`;
}

function resourceShapeMeta(shape) {
  const text = String(shape ?? "");
  return RESOURCE_SHAPE_VISUALS[text]
    ?? RESOURCE_SHAPE_VISUALS_BY_ID[text]
    ?? { symbol: "◇", color: "var(--muted)" };
}

function resourceLiquidClass(liquid) {
  return liquid === 1 ? "liquid-yin" : liquid === 2 ? "liquid-yang" : "liquid-empty";
}

// 渲染拥有者可见的四区资源流转面板：每个 JAR 都是独立身份卡片，
// 展示形状符号/颜色、液性标记、短 JarId 与锁定状态；散装液体则按类型计量。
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

const PATTERN_AFFECTED_LABELS = { Enemy: "敌方", Ally: "己方", Both: "敌友双方" };

function describeOrderSkill(skill) {
  if (!skill) return "未绑定技能";
  const effect = skill.effect === "Heal" ? `治疗 ${skill.value}` : `伤害 ${skill.value}`;
  const side = PATTERN_AFFECTED_LABELS[skill.affected]
    ?? (skill.targetSide === "Ally" ? "友方" : "敌方");
  const mode = skill.targetMode === "Group"
    ? `至多 ${skill.maxTargets} 个目标`
    : skill.targetMode === "Random"
      ? `随机 ${skill.maxTargets} 个目标`
      : "单个目标";
  const self = skill.allowSelf ? " · 可含自己" : "";
  const anchored = skill.centerAnchored === true || skill.patternWidth > 1;
  const pattern = anchored ? ` · 形式宽度 ${skill.patternWidth ?? 1}（中心格锚定）` : "";
  const emptyCast = skill.requiresOccupant === false ? " · 可施放空格" : "";
  const blocker = skill.blocker === "FirstEligible" ? " · 射线首个阻拦" : "";
  return `${skill.name}：${effect} · ${side} · ${mode} · 射程 ${skill.range}${self}${pattern}${emptyCast}${blocker}`;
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



  function renderDomainPanel() {
    const state = getState();
    const root = $("domain");
    const panel = $("domainPanel");
    if (!root || !panel) return;
    const view = state.view;
    const visible = Boolean(view && !state.preparation);
    panel.hidden = !visible;
    root.replaceChildren();
    if (!visible) return;
    const branch = state.draft?.view ?? view;
    appendOwnDomains(root, branch);
  }

  function renderEvents({ stateUpdated = false } = {}) {
      const state = getState();
      const timeline = eventTimeline;
    const log = $("eventLog");
    const previousScrollTop = log?.scrollTop ?? 0;
    const pill = $("eventCountPill");
    const events = state?.events ?? [];
    const query = timeline.query.trim().toLocaleLowerCase();
    const recent = query ? events : events.slice(-200);
    const filtered = recent.filter((event) => {
      if (timeline.category !== "all" && eventCategory(event.kind) !== timeline.category) return false;
      if (!query) return true;
      const searchable = [
        eventLabels[event.kind] ?? event.kind,
        formatEvent(event),
        event.sequence,
        event.revision,
        event.round,
        event.worldTick,
        event.unitId,
        event.targetUnitId,
      ].filter(value => value != null).join(" ").toLocaleLowerCase();
      return searchable.includes(query);
    });
    if (pill) {
      pill.textContent = query || timeline.category !== "all"
        ? `${filtered.length} / ${recent.length} 条`
        : `${events.length} 条`;
      pill.setAttribute("aria-label", `当前显示 ${filtered.length} 条，最近事件 ${recent.length} 条，总计 ${events.length} 条`);
    }
    if (!log) return;
    if (!recent.length) {
      log.innerHTML = `<div class="empty-state">暂无事件。准备锁定、翻开、tick 与战斗行动会按时间顺序记录在这里。</div>`;
      return;
    }
    if (!filtered.length) {
      log.innerHTML = `<div class="empty-state">没有符合当前条件的事件。试试其他关键词或切换事件类型。</div>`;
      return;
    }
    log.innerHTML = filtered.map((event) => {
      const tone = EVENT_TONES[event.kind] ? ` ${EVENT_TONES[event.kind]}` : "";
      const cause = event.causeSequence != null
        ? ` <button type="button" class="cause-link" data-cause-sequence="${event.causeSequence}" aria-label="定位起因事件 ${event.causeSequence}">起因 #${event.causeSequence}</button>`
        : "";
      const meta = [`Rev ${event.revision}`];
      if (event.round != null) meta.push(`回合 ${event.round}`);
      if (event.worldTick != null) meta.push(`Tick ${event.worldTick}`);
      return `<article class="event-item${tone}" id="event-${event.sequence}" data-event-category="${eventCategory(event.kind)}" tabindex="-1">
        <div class="event-heading">
          <span class="event-seq">#${event.sequence}</span>
          <span class="event-kind">${htmlEscape(eventLabels[event.kind] ?? event.kind)}</span>
          <span class="event-meta">${htmlEscape(meta.join(" · "))}</span>
        </div>
        <div class="event-text">${htmlEscape(formatEvent(event))}${cause}</div>
      </article>`;
    }).join("");
    if (stateUpdated && timeline.followLatest) log.scrollTop = log.scrollHeight;
    else log.scrollTop = previousScrollTop;
  }

  return { renderEvents, renderDomainPanel, setEventQuery, setEventCategory, setEventFollowLatest, resetEventFilters, ownUnit, unitName, unitRef, formatDamageDetail, formatEvent, appendOwnDomains, appendDomain, appendSkillSlotSummary, appendSkillInstanceCatalog, findSkillOrderInstance, appendOrderStageSummary, describeDamagePanel, describeWeapon, describeModuleParameters, appendProjectedDetails, appendExpectedResources, appendCauseReference, appendOntologyDetails, resourceZoneLabel, resourceShapeMeta, resourceLiquidClass, appendResourceFlowBoard, appendResourceWorldDetails, describeOrderSkill, previewEffectDescription };
}
