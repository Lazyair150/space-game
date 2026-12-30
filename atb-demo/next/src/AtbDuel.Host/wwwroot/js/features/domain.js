import { describeWeaponSemantics } from "../core/combat-semantics.js";
import { createDomainEventsFeature } from "./domain-events.js";
import { createDomainOntologyFeature } from "./domain-ontology.js";
import { createDomainOrdersFeature } from "./domain-orders.js";
import { createDomainResourcesFeature } from "./domain-resources.js";

// Character domain projection feature: composes the event timeline, resource world,
// order stage and ontology sub-projections; owns only the character-owned domain view.
export function createDomainFeature(dependencies) {
  const { $, button, capacityLabel, el, EXECUTION_STATE_LABELS, focusEventRow, getState, htmlEscape, liquidLabel, MODULE_KINDS, orderStageLabel, prepChannelName, prepShapeId, producerOutputLabel, weaponName, eventLabels, buildSkillTrace, describeDamageBreakdown } = dependencies;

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

  const eventsFeature = createDomainEventsFeature({
    $, getState, htmlEscape, eventLabels, orderStageLabel, prepChannelName, unitRef, describeDamageBreakdown,
  });
  const resourcesFeature = createDomainResourcesFeature({
    EXECUTION_STATE_LABELS, capacityLabel, el, htmlEscape, liquidLabel, orderStageLabel,
  });
  const ordersFeature = createDomainOrdersFeature({
    EXECUTION_STATE_LABELS, capacityLabel, el, liquidLabel, orderStageLabel, producerOutputLabel,
  });
  const ontologyFeature = createDomainOntologyFeature({
    button, el, liquidLabel, orderStageLabel, producerOutputLabel, focusEventRow,
  });

  const {
    renderEvents, setEventQuery, setEventCategory, setEventFollowLatest, resetEventFilters,
    formatEvent, formatDamageDetail, eventCategory,
  } = eventsFeature;
  const {
    appendResourceFlowBoard, appendResourceWorldDetails,
    resourceZoneLabel, resourceShapeMeta, resourceLiquidClass,
  } = resourcesFeature;
  const {
    appendOrderStageSummary, appendExpectedResources, describeOrderSkill, describeModuleParameters,
  } = ordersFeature;
  const { appendCauseReference, appendOntologyDetails } = ontologyFeature;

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
        const trace = buildSkillTrace(getState()?.events ?? [], instance.id);
        if (trace.length) {
          const traceButton = button("追溯本局效果（" + trace.length + " 条）", () => {
            setEventQuery(instance.id);
            const search = $("eventSearch");
            if (search) search.value = instance.id;
            renderEvents({ stateUpdated: true });
          }, "btn subtle small");
          card.appendChild(traceButton);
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

  function appendProjectedDetails(root, own) {
    if (own?.currentWeapon) root.appendChild(el("div", "order-skill-line", `当前武器参数：${describeWeapon(own.currentWeapon)}`));
    if (own?.reserveWeapon) root.appendChild(el("div", "order-skill-line", `备用武器参数：${describeWeapon(own.reserveWeapon)}`));
    appendOntologyDetails(root, own);
    appendResourceWorldDetails(root, own);
    appendExpectedResources(root, own?.domain?.readouts ?? []);
  }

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
        return `候选集合 ${effect.candidateCount ?? "?"} 个之一（实际命中与后续状态不可提前确定）`;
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

  return {
    renderEvents, renderDomainPanel, setEventQuery, setEventCategory, setEventFollowLatest, resetEventFilters,
    ownUnit, unitName, unitRef, formatDamageDetail, formatEvent, eventCategory,
    appendOwnDomains, appendDomain, appendSkillSlotSummary, appendSkillInstanceCatalog,
    findSkillOrderInstance, appendOrderStageSummary, describeDamagePanel, describeWeapon,
    describeModuleParameters, appendProjectedDetails, appendExpectedResources,
    appendCauseReference, appendOntologyDetails,
    resourceZoneLabel, resourceShapeMeta, resourceLiquidClass, appendResourceFlowBoard, appendResourceWorldDetails,
    describeOrderSkill, previewEffectDescription,
  };
}
