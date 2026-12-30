// Battle statistics, match side summary and hot-seat handoff projection.
export function createBattleTelemetryFeature(dependencies) {
  const { $, getState, getMetaInfo, getLastSeed, el, htmlEscape, sideName, isPublicView, sideLabel, roleDisplayName, conceptSlots, eventLabels, orderStageLabel, isAwaitingHandoff, cancelAutoTick } = dependencies;

  function renderSideSummary() {
    const state = getState();
    const metaInfo = getMetaInfo();
    const root = $("sideSummary");
    if (!root) return;
    if (!state?.view || state?.preparation) { root.innerHTML = ""; return; }
    const view = state?.view;
    const info = `<div class="summary-card">
      <h3>对局信息</h3>
      <div class="kv"><span>随机种子</span><b>${htmlEscape(state?.seed ?? getLastSeed() ?? "—")}</b></div>
      <div class="kv"><span>内容版本</span><code>${htmlEscape(metaInfo?.content?.contentVersion ?? "—")}</code></div>
      <div class="kv"><span>修订号</span><b>${view.battle.revision}</b></div>
      <div class="kv"><span>当前视角</span><b>${isPublicView() ? "公开观战" : sideLabel(state?.hotSeat ? (state?.activeSeat ?? "Player0") : (view.viewer === "Player1" ? "Player1" : "Player0"))}${state?.hotSeat && !isPublicView() ? "（热座）" : ""}</b></div>
    </div>`;
    const sides = ["Player0", "Player1"].map((side, index) => {
      const units = view.battle.units.filter((unit) => unit.side === side).sort((a, b) => a.cell - b.cell);
      const unitsHtml = units.length
        ? units.map((unit) => `<div class="side-unit ${unit.dead ? "dead" : ""}"><span>${htmlEscape(roleDisplayName(unit.roleId, unit.roleName))} · 格${unit.cell}</span><span class="muted">HP ${unit.hp}/${unit.maxHp} · ${unit.acted ? "已行动" : `进度 ${unit.progress}/${unit.tickTarget}`}</span></div>`).join("")
        : `<div class="muted small">尚未上阵</div>`;
      return `<div class="side-card side-${index}"><h3>${sideLabel(side)}</h3><div class="side-units">${unitsHtml}</div></div>`;
    }).join("");
    const conceptIds = state?.concepts?.ids ?? {};
    const conceptSignatures = state?.concepts?.signatures ?? {};
    const conceptRows = conceptSlots.map((slot) => {
      const id = conceptIds[slot.id] ?? "—";
      const signature = conceptSignatures[slot.id] ?? "—";
      return `<div class="kv"><span>${htmlEscape(slot.label)}</span><b title="${htmlEscape(signature)}">${htmlEscape(id)}</b></div>`;
    }).join("");
    const concepts = `<details class="rules-card">
      <summary>本局概念与阶段图</summary>
      <div class="kv"><span>阶段节点</span><b>${htmlEscape(view.battle.phase ?? "—")}</b></div>
      <div class="kv"><span>回放摘要</span><code>${htmlEscape(String(state?.replayDigest ?? "—").slice(0, 16))}</code></div>
      ${conceptRows}
      <p class="helper">胜负、结算、运动、节奏与可见性等策略由上述概念编译进内核；可用行动由权威候选给出。</p>
    </details>`;
    root.innerHTML = `${info}<div class="side-summary-grid">${sides}</div>${concepts}`;
  }

  function renderBattleHandoff() {
    const state = getState();
    const overlay = $("handoverOverlay");
    if (!overlay) return;
    const awaiting = isAwaitingHandoff();
    overlay.hidden = !awaiting;
    if (!awaiting) return;
    cancelAutoTick();
    const nextSeat = state?.pendingSeat;
    const pendingId = state?.view?.battle?.pendingUnitId ?? null;
    const unit = (state?.view?.battle?.units ?? []).find((item) => item.unitId === pendingId);
    $("handoverTitle").textContent = `请将设备交给${sideLabel(nextSeat)}`;
    $("handoverText").textContent = unit
      ? `轮到${sideLabel(nextSeat)}行动：${roleDisplayName(unit.roleId, unit.roleName)}（单位 #${unit.unitId}，格位 ${unit.cell}）已满格待指派。交接期间页面只保留公开战场；点击确认后由该席接手视角。`
      : `轮到${sideLabel(nextSeat)}行动。点击确认后由该席接手视角。`;
  }

  function renderTelemetry() {
    const state = getState();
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
    const appendMetricCards = (container, entries) => {
      const grid = el("div", "telemetry-grid");
      for (const [label, value] of entries) {
        const card = el("div", "telemetry-metric");
        card.appendChild(el("span", "", label));
        card.appendChild(el("b", "", value ?? 0));
        grid.appendChild(card);
      }
      container.appendChild(grid);
    };
    appendMetricCards(root, metrics.slice(0, 4));
    if (metrics.length > 4) {
      const moreMetrics = el("details", "telemetry-breakdown");
      moreMetrics.appendChild(el("summary", "", `更多运行统计 · ${metrics.length - 4} 项`));
      appendMetricCards(moreMetrics, metrics.slice(4));
      root.appendChild(moreMetrics);
    }
    const appendBreakdown = (label, values, mapper = (key) => key) => {
      const details = el("details", "telemetry-breakdown"); details.appendChild(el("summary", "", label));
      const entries = Object.entries(values ?? {}).sort(([a], [b]) => a.localeCompare(b));
      if (!entries.length) details.appendChild(el("div", "muted small", "暂无记录。"));
      for (const [key, value] of entries) { const row = el("div", "telemetry-row"); row.appendChild(el("span", "", mapper(key))); row.appendChild(el("b", "", value)); details.appendChild(row); }
      root.appendChild(details);
    };
    appendBreakdown("事件类型分布", report.eventsByKind, (key) => eventLabels[key] ?? key);
    appendBreakdown("执行动作分布", report.actionsByKind);
    appendBreakdown("订单结果分布", report.orderOutcomes, (key) => orderStageLabel(key));
    const concepts = el("details", "telemetry-breakdown");
    concepts.appendChild(el("summary", "", "本局概念签名"));
    const ids = state?.concepts?.ids ?? {};
    const signatures = state?.concepts?.signatures ?? {};
    for (const slot of conceptSlots) {
      const row = el("div", "telemetry-row");
      row.appendChild(el("span", "", `${slot.label} · ${ids[slot.id] ?? "—"}`));
      row.appendChild(el("code", "", signatures[slot.id] ?? "—"));
      concepts.appendChild(row);
    }
    root.appendChild(concepts);
  }

  return { renderSideSummary, renderBattleHandoff, renderTelemetry };
}
