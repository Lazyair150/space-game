// Order execution and expected-resource projection: derived read-only views of domain monitors.
export function createDomainOrdersFeature(dependencies) {
  const { EXECUTION_STATE_LABELS, capacityLabel, el, liquidLabel, orderStageLabel, producerOutputLabel } = dependencies;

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
    const anchored = skill.centerAnchored === true;
    const pattern = anchored ? ` · 形式宽度 ${skill.patternWidth ?? 1}（中心格锚定）` : "";
    const emptyCast = skill.requiresOccupant === false ? " · 可施放空格" : "";
    const blocker = skill.blocker === "FirstUnit" ? " · 首个占位单位阻拦" : "";
    return `${skill.name}：${effect} · ${side} · ${mode} · 射程 ${skill.range}${self}${pattern}${emptyCast}${blocker}`;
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

  return { appendOrderStageSummary, appendExpectedResources, describeOrderSkill, describeModuleParameters };
}
