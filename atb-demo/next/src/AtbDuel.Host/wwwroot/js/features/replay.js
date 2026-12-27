// Read-only replay UI and export workflow. The feature owns its snapshot document;
// host state, rendering primitives and domain renderers are injected at composition time.
export function createReplayFeature({
  $, el, getState, setNotice, fetchReadOnlyReplay, API, setState,
  isBusy, isPublicView, onTranscriptImported,
  statusLabels, eventLabels, conceptSlots, sideName, appendDomain, formatEvent,
  resetEventFilters, renderEvents, renderBattleWorkspace, getBattleActiveTab, setBattleActiveTab,
}) {
  let replayDocument = null;

  function focusEventRow(sequence) {
    let row = document.getElementById("event-" + sequence);
    if (!row && (state?.events ?? []).some(event => event.sequence === sequence)) {
      // 因果链接优先于当前搜索/筛选条件：先显示其来源事件。
      domainFeature.resetEventFilters();
      const search = $("eventSearch");
      const category = $("eventCategoryFilter");
      if (search) search.value = "";
      if (category) category.value = "all";
      renderEvents();
      row = document.getElementById("event-" + sequence);
    }
    if (!row) {
      setNotice(`起因事件 #${sequence} 不在当前视角可见的事件窗口内。`);
      return;
    }
    // 因果导航必须先展开事件时间线工作区；如果面板仍处于
    // display:none 状态，浏览器会忽略其中的焦点定位请求。
    if (battleActiveTab !== "events") {
      battleActiveTab = "events";
      renderBattleWorkspace();
    }
    const reduceMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches ?? false;
    row.scrollIntoView({ behavior: reduceMotion ? "auto" : "smooth", block: "center" });
    row.focus({ preventScroll: true });
    row.classList.remove("flash");
    void row.offsetWidth;
    row.classList.add("flash");
    setTimeout(() => row.classList.remove("flash"), 1600);
  }

  function reset() {
    replayDocument = null;
  }

  function downloadReplay(documentValue) {
    const blob = new Blob([JSON.stringify(documentValue, null, 2)], { type: "application/json;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = `atb-duel-readonly-replay-seed-${getState()?.seed ?? "unknown"}.json`;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  async function exportReadOnlyReplay() {
    try {
      const exported = await fetchReadOnlyReplay();
      downloadReplay(exported);
      setNotice("已下载只读回放 JSON（仅查看，不含导入入口）。", true);
    } catch (error) {
      setNotice("导出只读回放失败：" + error.message);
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
    if (isBusy() || isPublicView()) return;
    const raw = $("replayText")?.value?.trim() ?? "";
    if (!raw) { setNotice("请先粘贴回放 JSON。"); return; }
    let parsed;
    try { parsed = JSON.parse(raw); }
    catch { setNotice("回放 JSON 语法无效。"); return; }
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
      setState(data);
      reset();
      if ($("replayDialog")?.open) $("replayDialog").close();
      onTranscriptImported(data);
    } catch (error) {
      setNotice(`回放导入失败：${error.message}`);
    }
  }

  function appendReplayView(root, view, title) {
    const section = el("section", "replay-section");
    section.appendChild(el("h3", "", title));
    const battle = view.battle;
    section.appendChild(el("div", "replay-summary",
      `状态 ${statusLabels[view.status] ?? view.status} · 回合 ${battle.round} · tick ${battle.worldTick} · 阶段 ${battle.phase} · 结果 ${battle.outcome ?? "-"}`));
    const units = el("div", "replay-units");
    for (const unit of battle.units) {
      const side = sideName(unit.side);
      const weapon = unit.currentWeaponId ?? "无";
      const revealed = unit.revealedWeaponIds?.length ? ` · 已揭示 [${unit.revealedWeaponIds.join(", ")}]` : "";
      units.appendChild(el("div", "detail-line",
        `${side} · 单位 #${unit.unitId} · 角色 ${unit.roleName ?? unit.roleId ?? "-"} · 格 ${unit.cell} · HP ${unit.hp}/${unit.maxHp} · 进度 ${unit.progress}/${unit.tickTarget ?? "?"} · 武器 ${weapon}${unit.hasHiddenReserve ? " · 备用未揭示" : ""}${revealed}${unit.dead ? " · 已倒下" : ""}`));
    }
    section.appendChild(units);
    for (const own of view.ownUnits ?? []) {
      const domainView = el("div", "domain replay-domain");
      appendDomain(domainView, view, own);
      section.appendChild(domainView);
    }
    root.appendChild(section);
  }

  function appendReplayContext(root, context) {
    if (!context) return;
    const section = el("section", "replay-section replay-context");
    section.appendChild(el("h3", "", "配置摘要与概念签名"));
    const digestDetails = el("details", "detail-disclosure");
    digestDetails.appendChild(el("summary", "", "查看 KernelCanonical 配置摘要 v6"));
    digestDetails.appendChild(el("code", "", context.configurationDigest ?? "—"));
    section.appendChild(digestDetails);
    const concepts = context.concepts ?? {};
    const ids = concepts.ids ?? {};
    const signatures = concepts.signatures ?? {};
    for (const slot of conceptSlots) {
      const row = el("div", "replay-context-row");
      const descriptor = (context.conceptCatalog ?? []).find(item => item.slot === slot.id && item.id === ids[slot.id]);
      row.appendChild(el("strong", "", `${slot.label} · ${descriptor?.name ?? ids[slot.id] ?? "—"}（${ids[slot.id] ?? "—"}）`));
      const diagnostics = el("details", "detail-disclosure");
      diagnostics.appendChild(el("summary", "", "查看签名与能力"));
      diagnostics.appendChild(el("code", "", signatures[slot.id] ?? "—"));
      for (const capability of descriptor?.capabilities ?? []) diagnostics.appendChild(el("div", "loadout-sub", capability));
      row.appendChild(diagnostics);
      section.appendChild(row);
    }
    const phaseDetails = el("details", "detail-disclosure");
    phaseDetails.appendChild(el("summary", "", `阶段图 ${context.phaseGraphId} · ${context.phaseNodes?.length ?? 0} 个节点 · ${context.phaseTransitions?.length ?? 0} 条迁移`));
    const phaseBody = el("div", "detail-body");
    phaseBody.appendChild(el("div", "detail-line", `实际阶段轨迹：${(context.phaseTrace ?? []).join(" → ") || "—"}`));
    for (const node of context.phaseNodes ?? []) phaseBody.appendChild(el("div", "detail-line", `${node.name ?? node.id} · ${node.id} · 能力 ${(node.capabilities ?? []).join("、") || "无"}`));
    for (const edge of context.phaseTransitions ?? []) phaseBody.appendChild(el("div", "detail-line", `${edge.fromPhaseId} —${edge.trigger}→ ${edge.toPhaseId}`));
    phaseDetails.appendChild(phaseBody);
    section.appendChild(phaseDetails);
    const protocolDetails = el("details", "detail-disclosure");
    protocolDetails.appendChild(el("summary", "", `准备协议 ${context.preparationProtocolId} · ${context.preparationNodes?.length ?? 0} 个节点 · ${context.preparationTransitions?.length ?? 0} 条迁移`));
    const protocolBody = el("div", "detail-body");
    protocolBody.appendChild(el("div", "detail-line", `实际准备轨迹：${(context.preparationTrace ?? []).join(" → ") || "—"}`));
    for (const node of context.preparationNodes ?? []) protocolBody.appendChild(el("div", "detail-line", `${node.id} · 能力 ${(node.capabilities ?? []).join("、") || "无"}`));
    for (const edge of context.preparationTransitions ?? []) protocolBody.appendChild(el("div", "detail-line", `${edge.from} —${edge.trigger}→ ${edge.to}`));
    protocolDetails.appendChild(protocolBody);
    section.appendChild(protocolDetails);
    root.appendChild(section);
  }

  function renderReplayDialog() {
    const body = $("replayBody");
    const meta = $("replayMeta");
    body.replaceChildren();
    if (!replayDocument) return;
    const replay = replayDocument.replay;
    meta.textContent = `只读 · 格式 ${replayDocument.format} · API ${replayDocument.apiVersion} · 内容 ${replayDocument.contentVersion} · 视角 ${replay.viewer}`;
    body.appendChild(el("div", "replay-warning", "以下是导出瞬间的静态快照，不会随实时对局更新；包含初始配置与导出时的当前投影，不提供导入、恢复或继续行动。"));
    appendReplayContext(body, replayDocument.context);
    appendReplayView(body, replay.initialView, "初始配置（开战前；含己方私有资源世界）");
    const finalWrap = el("section", "replay-section");
    finalWrap.appendChild(el("h3", "", "导出时的当前投影"));
    const finalView = replay.finalView;
    finalWrap.appendChild(el("div", "replay-summary",
      `状态 ${statusLabels[finalView.status] ?? finalView.status} · 回合 ${finalView.battle.round} · tick ${finalView.battle.worldTick} · 阶段 ${finalView.battle.phase} · 结果 ${finalView.battle.outcome ?? "-"}`));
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
      row.appendChild(el("span", "kind", eventLabels[event.kind] ?? event.kind));
      row.appendChild(el("span", "detail", formatEvent(event)));
      eventSection.appendChild(row);
    }
    body.appendChild(eventSection);
  }

  async function openReplayDialog() {
    const state = getState();
    if (!state?.view || state.preparation) {
      setNotice("完成双方编成并进入战斗后，才能查看只读回放。");
      return;
    }
    try {
      replayDocument = await fetchReadOnlyReplay();
      renderReplayDialog();
      const dialog = $("replayDialog");
      if (!dialog.open) dialog.showModal();
    } catch (error) {
      setNotice("读取只读回放失败：" + error.message);
    }
  }

  return { reset, exportReadOnlyReplay, exportSessionTranscript, importSessionTranscript, openReplayDialog, renderReplayDialog, focusEventRow };
}
