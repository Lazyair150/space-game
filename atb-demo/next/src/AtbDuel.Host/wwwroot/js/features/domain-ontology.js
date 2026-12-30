// State facts, provenance and domain event projection (owner-private causality view).
export function createDomainOntologyFeature(dependencies) {
  const { button, el, liquidLabel, orderStageLabel, producerOutputLabel, focusEventRow } = dependencies;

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

  return { appendCauseReference, appendOntologyDetails };
}
