// Resource world projection: pure ViewModel rendering for jar/liquid flow boards.
export function createDomainResourcesFeature(dependencies) {
  const { EXECUTION_STATE_LABELS, capacityLabel, el, htmlEscape, liquidLabel, orderStageLabel } = dependencies;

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

  return { appendResourceFlowBoard, appendResourceWorldDetails, resourceZoneLabel, resourceShapeMeta, resourceLiquidClass };
}
