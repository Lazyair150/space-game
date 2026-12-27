// Battle feature: battlefield navigation, match header and board projection.
// Live application state and cross-feature queries are injected at the composition boundary.
export function createBattleFeature(dependencies) {
  const { $, getBattleActiveTab, getState, getMetaInfo, getApiVersion, getLastSeed, statusLabels, isPublicView, sideLabel, updatePublicViewControl, updateMetaDisplay, getBattleUi, isAwaitingHandoff, cancelAutoTick, htmlEscape, roleDisplayName, weaponName, el, sideName, orderStageLabel, eventLabels, conceptSlots, describeDamagePanel, lockSlotLabels, previewEffectDescription, unitLabelFor, findSkillOrderInstance } = dependencies;
  const battleUi = getBattleUi();
  function resetComposerState() {
    battleUi.composer = { order: "PrepFirst", prep: null, combat: null };
    battleUi.history = [];
    battleUi.afterFirstContext = null;
    battleUi.error = null;
    battleUi.draftId = null;
    battleUi.syncing = false;
    battleUi.syncingToken++;
  }

  function resetBattleRuntime() {
    cancelAutoTick();
    battleUi.turnKey = null;
    battleUi.pendingId = null;
    battleUi.baseContext = { candidates: [], view: null };
    battleUi.submitting = false;
    battleUi.ticking = false;
    battleUi.autoTick = true;
    resetComposerState();
  }

  function syncBattleTurnFromState() {
    const state = getState();
    if (isPublicView()) {
      cancelAutoTick();
      battleUi.turnKey = null;
      battleUi.pendingId = null;
      resetComposerState();
      battleUi.baseContext = { candidates: [], view: state?.view ?? null };
      return;
    }
    const view = state?.view;
    const active = view?.status === "Active";
    const pendingId = view?.battle?.pendingUnitId ?? null;
    const key = `${state?.activeSeat ?? ""}:${view?.viewer ?? ""}:${pendingId ?? ""}`;
    if (!active) {
      if (battleUi.turnKey !== key) {
        battleUi.turnKey = key;
        resetComposerState();
        battleUi.baseContext = { candidates: [], view: null };
      }
      battleUi.pendingId = null;
      return;
    }
    if (battleUi.turnKey === key) {
      if (pendingId == null) battleUi.pendingId = null;
      return;
    }
    battleUi.turnKey = key;
    resetComposerState();
    battleUi.pendingId = pendingId;
    const handoff = isAwaitingHandoff();
    battleUi.baseContext = handoff
      ? { candidates: [], view }
      : { candidates: state.availableActions ?? [], view };
  }

  function composerPrepStep(prep) {
    if (!prep) return null;
    if (prep.kind === "Switch") return { actionId: "prep.switch" };
    if (prep.kind === "Swap") return { actionId: "prep.swap", targetUnitId: prep.targetUnitId ?? null, targetPositionId: prep.targetPositionId };
    return null;
  }

  function composerCombatStep(combat) {
    if (!combat) return null;
    if (combat.kind === "Attack") {
      return { actionId: "combat.attack", targetUnitId: combat.targetUnitId ?? null };
    }
    if (combat.kind === "Skill") {
      return {
        actionId: "combat.use_skill",
        targetUnitId: combat.targetUnitId ?? null,
        skillInstanceId: combat.skillInstanceId,
        skillOrderInstanceId: combat.skillOrderInstanceId,
        optionId: combat.optionId,
        optionVersion: combat.optionVersion,
      };
    }
    return null;
  }

  function buildComposerSteps(composer = battleUi.composer) {
    const prep = composerPrepStep(composer.prep);
    const combat = composerCombatStep(composer.combat);
    const steps = [];
    if (composer.order === "CombatFirst") {
      if (combat) steps.push(combat);
      if (prep) steps.push(prep);
    } else {
      if (prep) steps.push(prep);
      if (combat) steps.push(combat);
    }
    return steps;
  }

  function pushComposerHistory() {
    battleUi.history.push(JSON.parse(JSON.stringify(battleUi.composer)));
    if (battleUi.history.length > 25) battleUi.history.shift();
  }

  function baseContext() {
    const state = getState();
    if (battleUi.baseContext?.view) return battleUi.baseContext;
    return { candidates: state?.availableActions ?? [], view: state?.view ?? null };
  }

  function prepOptionContext() {
    const composer = battleUi.composer;
    if (composer.order === "CombatFirst" && composer.combat && battleUi.afterFirstContext) {
      return battleUi.afterFirstContext;
    }
    return baseContext();
  }

  function combatOptionContext() {
    const composer = battleUi.composer;
    if (composer.order === "PrepFirst" && composer.prep && battleUi.afterFirstContext) {
      return battleUi.afterFirstContext;
    }
    return baseContext();
  }

  function describeComposer(composer = battleUi.composer) {
    const order = composer.order === "CombatFirst" ? "先交战后整备" : "先整备后交战";
    let prepText = "无整备";
    if (composer.prep?.kind === "Switch") prepText = "换武器";
    else if (composer.prep?.kind === "Swap") prepText = composer.prep.targetUnitId != null
      ? `换位→${unitLabelFor(composer.prep.targetUnitId)}`
      : `移动→${composer.prep.targetPositionId}`;
    let combatText = "无交战";
    if (composer.combat?.kind === "Attack") {
      combatText = composer.combat.targetUnitId != null
        ? `攻击→${unitLabelFor(composer.combat.targetUnitId)}`
        : "攻击（自动目标）";
    } else if (composer.combat?.kind === "Skill") {
      combatText = composer.combat.targetUnitId != null
        ? `技能→${unitLabelFor(composer.combat.targetUnitId)}`
        : "技能（自动目标）";
    }
    return `${order}：${prepText}；${combatText}`;
  }

  function describeComposerStep(step) {
    if (!step) return "";
    if (step.actionId === "prep.switch") return "换武器";
    if (step.actionId === "prep.swap") return step.targetUnitId != null
      ? `换位 → ${unitLabelFor(step.targetUnitId)}`
      : `移动 → ${step.targetPositionId}`;
    if (step.actionId === "combat.attack") {
      return step.targetUnitId != null ? `攻击 → ${unitLabelFor(step.targetUnitId)}` : "攻击（自动目标）";
    }
    if (step.actionId === "combat.use_skill") {
      return `技能实例 ${step.skillInstanceId} · 订单 ${step.skillOrderInstanceId}${step.targetUnitId != null ? ` → ${unitLabelFor(step.targetUnitId)}` : "（自动目标）"}`;
    }
    return String(step.actionId ?? "");
  }

  function describeComposerError(error) {
    if (!error) return "未知错误";
    if (typeof error === "string") return error;
    const head = [error.code, error.detail].filter(Boolean).join("：");
    const step = Number.isInteger(error.stepIndex) && error.stepIndex >= 0 ? `（步骤 ${error.stepIndex + 1}）` : "";
    return head ? `${head}${step}` : JSON.stringify(error);
  }


function renderBattleWorkspace() {
  const nav = $("battleWorkspaceNav");
  const main = $("battleMainCol");
  const side = $("battleSideCol");
  if (!nav || !main || !side) return;
  const layouts = {
    battle: { main: ["battlePanel", "resultPanel", "sessionPanel"], side: ["telemetryPanel", "timelinePanel"] },
    domain: { main: ["domainPanel"], side: [] },
    telemetry: { main: [], side: ["telemetryPanel"] },
    events: { main: [], side: ["timelinePanel"] },
    replay: { main: ["sessionPanel"], side: [] },
  };
  const layout = layouts[getBattleActiveTab()] ?? layouts.battle;
  const visible = new Set([...layout.main, ...layout.side]);
  for (const id of ["battlePanel", "domainPanel", "resultPanel", "sessionPanel", "telemetryPanel", "timelinePanel"]) {
    const panel = $(id);
    if (panel) panel.classList.toggle("workspace-panel-hidden", !visible.has(id));
  }
  main.classList.toggle("workspace-column-hidden", layout.main.length === 0);
  side.classList.toggle("workspace-column-hidden", layout.side.length === 0);
  $("battleRoot").classList.toggle("workspace-single-column", layout.main.length === 0 || layout.side.length === 0);
  for (const control of nav.querySelectorAll("[data-battle-tab]")) {
    const active = control.dataset.battleTab === getBattleActiveTab();
    control.classList.toggle("active", active);
    control.setAttribute("aria-current", active ? "page" : "false");
  }
}

function renderHeader() {
  const view = getState().view;
  const metrics = view?.battle;
  const apiText = `API ${getMetaInfo()?.apiVersion ?? view?.apiVersion ?? getApiVersion() ?? "-"}`;
  const apiPill = $("apiVersionPill");
  if (apiPill) {
    apiPill.textContent = apiText;
    apiPill.title = getMetaInfo()
      ? `内容 ${getMetaInfo().content?.contentVersion ?? "-"} · ${getMetaInfo().content?.contentHash ?? ""}`
      : "";
  }
  const statusPill = $("matchStatusPill");
  if (statusPill) {
    statusPill.textContent = `对局状态 ${statusLabels[view?.status] ?? view?.status ?? "—"}`;
    statusPill.className = "pill" + (view?.status === "Faulted" ? " danger" : "");
  }
  const phasePill = $("phasePill");
  if (phasePill) {
    const phaseId = view?.battle?.phase;
    phasePill.textContent = phaseId == null || phaseId === "" ? "阶段节点 —" : `阶段节点 ${phaseId}`;
    phasePill.className = "pill" + (phaseId != null && phaseId !== "" ? " accent" : "");
  }
  $("roundPill").textContent = metrics ? `回合 ${metrics.round}` : "回合 —";
  $("tickPill").textContent = metrics ? `Tick ${metrics.worldTick}` : "Tick —";
  $("revisionPill").textContent = metrics ? `Rev ${metrics.revision}` : "Rev —";
  const viewerSide = getState().hotSeat ? (getState().activeSeat ?? "Player0") : (view?.viewer === "Player1" ? "Player1" : "Player0");
  $("viewerPill").textContent = isPublicView() ? "视角 公开观战" : `视角 ${sideLabel(viewerSide)}${getState().hotSeat ? " · 热座" : ""}`;
  updatePublicViewControl();
  updateMetaDisplay();
}

function renderBoard() {
  const root = $("board");
  if (!root || !getState().view) return;
  const battle = getState().view.battle;
  const positions = [...(battle.positions ?? getBattleUi().battlefield?.positions ?? [])].sort((a, b) => a.cell - b.cell);
  const ownById = new Map((getState().view.ownUnits ?? []).map((unit) => [unit.unitId, unit]));
  const prepCandidates = prepOptionContext().candidates ?? [];
  const positionActions = new Map(prepCandidates
    .filter((candidate) => candidate.actionId === "prep.swap" && candidate.targetPositionId)
    .map((candidate) => [candidate.targetPositionId, candidate]));
  const canChoosePosition = battle.pendingUnitId != null
    && getState().view.status === "Active"
    && !isAwaitingHandoff()
    && !getBattleUi().syncing && !getBattleUi().submitting;
  const parts = [];
  for (const position of positions) {
    const cell = position.cell;
    const unit = battle.units.find((item) => item.cell === cell);
    const sideClass = position.side === "Player1" ? "side1" : "side0";
    if (!unit) {
      const action = canChoosePosition ? positionActions.get(position?.id) : null;
      const actionButton = action
        ? `<button type="button" class="position-action move" data-board-position="${htmlEscape(action.targetPositionId)}">移动到此空位</button>`
        : "";
      parts.push(`<div class="cell ${sideClass} empty ${action ? "position-target move-target" : ""}" data-position-id="${htmlEscape(position?.id ?? "")}"><span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? "—")}</span><span>空位</span>${actionButton}</div>`);
      continue;
    }
    const roleText = roleDisplayName(unit.roleId, unit.roleName);
    const pending = battle.pendingUnitId === unit.unitId;
    const full = unit.tickTarget > 0 && unit.progress >= unit.tickTarget;
    const hpPercent = unit.maxHp > 0 ? Math.max(0, Math.min(100, Math.round(unit.hp / unit.maxHp * 100))) : 0;
    const tickPercent = unit.tickTarget > 0 ? Math.max(0, Math.min(100, Math.round(unit.progress / unit.tickTarget * 100))) : 0;
    const badges = [`<span class="badge">${sideLabel(unit.side)}</span>`];
    if (unit.dead) badges.push(`<span class="badge danger">阵亡</span>`);
    else if (pending) badges.push(`<span class="badge gold">待行动</span>`);
    else if (unit.acted) badges.push(`<span class="badge">已行动</span>`);
    else if (full) badges.push(`<span class="badge gold">满格</span>`);
    const own = ownById.get(unit.unitId);
    const currentText = unit.currentWeaponId ? htmlEscape(weaponName(unit.currentWeaponId)) : "徒手";
    const revealed = unit.revealedWeaponIds ?? [];
    let reserveText;
    let reserveClass = "weapon-line";
    if (own?.reserveWeaponId) {
      reserveText = `${htmlEscape(weaponName(own.reserveWeaponId))}${revealed.includes(own.reserveWeaponId) ? "（已公开）" : "（仅己方可见）"}`;
    } else if (revealed.length) {
      const names = revealed.filter((id) => id !== unit.currentWeaponId).map((id) => weaponName(id));
      reserveText = names.length ? `${htmlEscape(names.join("、"))}（已公开）` : "—";
    } else if (unit.hasHiddenReserve) {
      reserveText = "暗置（未公开）";
      reserveClass = "weapon-hidden";
    } else {
      reserveText = "—";
    }
    const positionAction = canChoosePosition ? positionActions.get(position?.id) : null;
    const positionActionButton = positionAction
      ? `<button type="button" class="position-action swap" data-board-position="${htmlEscape(positionAction.targetPositionId)}">与此角色交换位置</button>`
      : "";
    parts.push(`<div class="cell ${sideClass} ${pending ? "pending" : ""} ${positionAction ? "position-target swap-target" : ""}" data-position-id="${htmlEscape(position?.id ?? unit.positionId ?? "")}">
      <span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? unit.positionId ?? "")}</span>
      <div class="unit-card ${unit.dead ? "dead" : ""}">
        <div class="unit-top"><span class="unit-name">${htmlEscape(roleText)}</span><span class="unit-owner">${sideLabel(unit.side)}</span></div>
        <div class="unit-persona">单位 #${unit.unitId}${unit.roleId ? ` · ${htmlEscape(unit.roleId)}` : ""}</div>
        <div class="unit-badges">${badges.join("")}</div>
        <div class="bar-label"><span>HP ${unit.hp}/${unit.maxHp} · 物甲 ${unit.physicalArmor ?? 0}/${unit.maxPhysicalArmor ?? 0} · 魔甲 ${unit.magicArmor ?? 0}/${unit.maxMagicArmor ?? 0}</span><span>${unit.dead ? "阵亡" : ""}</span></div>
        <div class="bar hp"><i class="${hpPercent <= 35 ? "low" : ""}" style="width:${hpPercent}%"></i></div>
        <div class="bar-label"><span>行动条 ${unit.progress}/${unit.tickTarget}</span><span>${unit.acted ? "已行动" : full ? "满格" : ""}</span></div>
        <div class="bar tick"><i class="${unit.acted ? "acted" : full ? "done" : ""}" style="width:${tickPercent}%"></i></div>
        <div class="weapon-line"><span class="label">当前</span> ${currentText}</div>
        <div class="${reserveClass}"><span class="label">备用</span> ${reserveText}</div>
      </div>
      ${positionActionButton}
    </div>`);
  }
  root.innerHTML = parts.join("");
}

  function renderResultPanel() {
    const state = getState();
    const panel = $("resultPanel");
    if (!panel) return;
    const view = state.view;
    const done = view?.status === "Completed";
    panel.hidden = !done;
    if (!done) return;
    const battle = view.battle;
    $("resultTitle").textContent = "对局结束";
    const digest = state.replayDigest ? ` · 回放摘要 ${String(state.replayDigest).slice(0, 16)}…` : "";
    $("resultText").textContent = `结果 ${battle.outcome ?? "—"} · 第 ${battle.round} 回合 · Tick ${battle.worldTick} · 修订号 ${battle.revision} · 随机种子 ${state.seed ?? getLastSeed() ?? "—"}${digest}`;
  }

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

  function renderPreviewBox() {
    const battleUi = getBattleUi();
    const state = getState();
    const composer = battleUi.composer;
    const steps = buildComposerSteps(composer);
    const lines = [];
    lines.push(`<div class="preview-line"><b>计划：</b>${htmlEscape(describeComposer(composer))}</div>`);
    const combatCtx = combatOptionContext();
    const actor = combatCtx.view?.battle?.units?.find((unit) => unit.unitId === battleUi.pendingId);
    if (actor) {
      const weapon = actor.currentWeaponId ? weaponName(actor.currentWeaponId) : "徒手";
      const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === battleUi.pendingId);
      const profile = ownActor?.currentWeapon;
      const profileText = profile
        ? `（${profile.targetMode === "Group" ? "群体" : profile.targetMode === "Random" ? "随机" : "单体"} 射程${profile.range}，伤害面板 ${describeDamagePanel(profile)}，段数 ${profile.hitCount}）`
        : "";
      lines.push(`<div class="preview-line"><b>交战视角：</b>格位 ${actor.cell} · 当前武器 ${htmlEscape(weapon)}${htmlEscape(profileText)}</div>`);
    }
    if (battleUi.error) {
      return `<div class="preview-box error"><div class="preview-title">预览拒绝</div><div>${htmlEscape(describeComposerError(battleUi.error))}</div>${lines.join("")}</div>`;
    }
    if (steps.length === 0) {
      lines.push(`<div class="preview-line muted">当前草稿：无行动（空过，不占锁槽，直接结束本次行动）。</div>`);
    } else if (state.planPreview) {
      if (!state.planPreview.accepted) {
        const rej = state.planPreview.reject;
        const stepText = rej && rej.stepIndex >= 0 ? `（步骤 ${rej.stepIndex + 1}）` : "";
        lines.push(`<div class="callout danger">预计拒绝：${htmlEscape(rej?.code ?? "Rejected")}${stepText}</div>`);
      } else {
        lines.push(`<div class="callout">预计校验通过：共 ${steps.length} 步。</div>`);
      }
      for (const stepPreview of state.planPreview.steps ?? []) {
        const step = (state.draft?.steps ?? steps)[stepPreview.stepIndex] ?? steps[stepPreview.stepIndex];
        const lock = stepPreview.lockSlot ? (lockSlotLabels[stepPreview.lockSlot] ?? stepPreview.lockSlot) : "—";
        let detail = "";
        if (stepPreview.reject) {
          detail = `<div class="muted small">预计拒绝：${htmlEscape(stepPreview.reject.code)}</div>`;
        } else if ((stepPreview.effects ?? []).length) {
          detail = `<div class="muted small">预计：${htmlEscape(stepPreview.effects.map(previewEffectDescription).join("；"))}</div>`;
        }
        lines.push(`<div class="preview-line">第 ${stepPreview.stepIndex + 1} 步 [${htmlEscape(lock)}] ${htmlEscape(describeComposerStep(step))}${detail}</div>`);
      }
      const effects = (state.planPreview.steps ?? []).flatMap((step) => step.effects ?? []);
      if (effects.some((effect) => effect.kind === "RandomChoice")) {
        lines.push(`<div class="callout warn">随机部分：结算时由服务端随机源决定；预览不消耗随机数、不预支随机结果。</div>`);
      }
    } else {
      lines.push(`<div class="muted small">${battleUi.syncing ? "正在刷新服务端预览…" : "等待服务端预览…"}</div>`);
    }
    const hasError = Boolean(battleUi.error || (state.planPreview && !state.planPreview.accepted));
    return `<div class="preview-box${hasError ? " error" : ""}"><div class="preview-title">${battleUi.syncing ? "服务端预览（刷新中…）" : "服务端预览（只读）"}</div>${lines.join("")}</div>`;
  }

  function renderActionPanel() {
    const state = getState();
    const battleUi = getBattleUi();
    const panel = $("actionPanel");
    const banner = $("pendingBanner");
    if (!panel) return;
    const view = state.view;
    if (!view) { panel.innerHTML = ""; if (banner) banner.hidden = true; return; }
    const status = view.status;
    if (isPublicView()) {
      if (banner) banner.hidden = true;
      panel.replaceChildren(el("div", "idle-card", "公开观战视角为只读：只能查看公开棋盘、事件与遥测，不能编排或提交行动。"));
      return;
    }
    if (status === "Completed") {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="idle-card">对局已结束。查看下方结果，或在「对局与回放」中开始新对局 / 导入回放。</div>`;
      return;
    }
    if (status === "Faulted") {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="error-card">会话已故障隔离：不能继续推进或提交。可在「对局与回放」开始新对局或导入回放。</div>`;
      return;
    }
    if (status === "Paused") {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="idle-card">会话处于历史暂停状态；本页不提供控制端点，请开始新对局或导入回放。</div>`;
      return;
    }
    if (status !== "Active") {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="idle-card">等待会话进入可行动状态。</div>`;
      return;
    }
    if (isAwaitingHandoff()) {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="idle-card">请先完成设备交接。</div>`;
      return;
    }
    const pendingId = view.battle.pendingUnitId;
    if (pendingId == null) {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="idle-card">行动条推进中：${battleUi.autoTick
        ? `页面每 ${battleUi.tickSpeed} ms 显式提交一次 <code>AdvanceTick</code>（宿主表现层定时，可暂停 / 调速）`
        : "自动推进已暂停，点击「继续推进」或「推进 1 tick」"}。产生满格单位后世界暂停并等待该方指派行动。</div>`;
      return;
    }
    const pendingUnit = view.battle.units.find((unit) => unit.unitId === pendingId);
    if (!pendingUnit) {
      if (banner) banner.hidden = true;
      panel.innerHTML = `<div class="error-card">待行动单位不在当前快照中。</div>`;
      return;
    }
    const branchView = state.draft?.view ?? view;
    const branchActor = branchView.battle.units.find((unit) => unit.unitId === pendingId) ?? pendingUnit;
    const roleText = roleDisplayName(branchActor.roleId, branchActor.roleName);
    const branchWeapon = branchActor.currentWeaponId ? weaponName(branchActor.currentWeaponId) : "徒手";
    if (banner) {
      banner.hidden = false;
      banner.innerHTML = `<b>待指派行动</b>：${htmlEscape(roleText)}（${sideLabel(pendingUnit.side)}）· 格位 ${branchActor.cell} · 当前武器 ${htmlEscape(branchWeapon)} · 行动条 ${branchActor.progress}/${branchActor.tickTarget}`;
    }
  
    const composer = battleUi.composer;
    const disabled = battleUi.syncing || battleUi.submitting ? " disabled" : "";
    const orderButtons = [["PrepFirst", "先整备后交战"], ["CombatFirst", "先交战后整备"]].map(([value, label]) =>
      `<button type="button" class="btn subtle ${composer.order === value ? "sel" : ""}" data-action-order="${value}"${disabled}>${label}</button>`
    ).join("");
  
    const prepCtx = prepOptionContext();
    const prepCandidates = prepCtx.candidates ?? [];
    const hasSwitch = prepCandidates.some((candidate) => candidate.actionId === "prep.switch");
    const swapPositions = [...new Map(prepCandidates
      .filter((candidate) => candidate.actionId === "prep.swap" && candidate.targetPositionId)
      .map((candidate) => [candidate.targetPositionId, candidate])).values()];
    let prepHtml = `<button type="button" class="btn subtle ${composer.prep == null ? "sel" : ""}" data-prep-kind="None"${disabled}>无整备</button>`;
    if (hasSwitch) {
      prepHtml += `<button type="button" class="btn subtle ${composer.prep?.kind === "Switch" ? "sel" : ""}" data-prep-kind="Switch"${disabled}>换武器</button>`;
    }
    for (const candidate of swapPositions) {
      const targetId = candidate.targetUnitId ?? null;
      const positionId = candidate.targetPositionId;
      const active = composer.prep?.kind === "Swap" && composer.prep.targetPositionId === positionId;
      const label = targetId != null
        ? `换位 → ${htmlEscape(unitLabelFor(targetId, prepCtx.view))}`
        : `移动 → 空位 ${htmlEscape(positionId)}`;
      prepHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-prep-kind="Swap" data-prep-position="${htmlEscape(positionId)}" ${targetId != null ? `data-prep-target="${targetId}"` : ""}${disabled}>${label}</button>`;
    }
  
    const combatCtx = combatOptionContext();
    const combatCandidates = combatCtx.candidates ?? [];
    const knownActionIds = new Set(["prep.swap", "prep.switch", "combat.attack", "combat.use_skill"]);
    const extensionContext = baseContext();
    battleUi.extensionCandidates = (extensionContext.candidates ?? [])
      .filter(candidate => candidate.actionId && !knownActionIds.has(candidate.actionId));
    const extensionHtml = battleUi.extensionCandidates.map((candidate, index) => {
      const targetLabel = candidate.targetUnitId != null
        ? " → " + unitLabelFor(candidate.targetUnitId, extensionContext.view)
        : candidate.targetPositionId
          ? " → " + candidate.targetPositionId
          : "";
      return `<button type="button" class="btn subtle" data-extension-action="${index}"${disabled}>${htmlEscape(candidate.actionId + targetLabel)}</button>`;
    }).join("");
    const attackCandidates = combatCandidates.filter((candidate) => candidate.actionId === "combat.attack");
    const skillCandidates = combatCandidates.filter((candidate) => candidate.actionId === "combat.use_skill");
    let combatHtml = `<button type="button" class="btn subtle ${composer.combat == null ? "sel" : ""}" data-combat-kind="None"${disabled}>无交战操作</button>`;
    if (!attackCandidates.length) {
      combatHtml += `<span class="option-label">攻击：射程内没有合法敌人</span>`;
    } else {
      const seen = new Set();
      for (const candidate of attackCandidates) {
        const targetId = candidate.targetUnitId ?? null;
        const key = `attack:${targetId ?? "auto"}`;
        if (seen.has(key)) continue;
        seen.add(key);
        const active = composer.combat?.kind === "Attack" && (composer.combat.targetUnitId ?? null) === targetId;
        if (targetId == null) {
          const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === pendingId);
          const mode = ownActor?.currentWeapon?.targetMode ?? "Single";
          const modeLabel = mode === "Random"
            ? "随机攻击（自动选取射程内目标）"
            : mode === "Group" ? "群体攻击（射程内全部敌人）" : "攻击";
          combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack"${disabled}>${modeLabel}</button>`;
        } else {
          combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack" data-combat-target="${targetId}"${disabled}>攻击 → ${htmlEscape(unitLabelFor(targetId, combatCtx.view))}</button>`;
        }
      }
    }
    if (!skillCandidates.length) {
      combatHtml += `<span class="option-label">技能：当前武器无可用技能或无合法目标</span>`;
    } else {
      const seenSkill = new Set();
      for (const candidate of skillCandidates) {
        const targetId = candidate.targetUnitId ?? null;
        const skill = candidate.skill;
        const key = `skill:${candidate.skillInstanceId ?? "?"}:${candidate.skillOrderInstanceId ?? "?"}:${targetId ?? "auto"}`;
        if (seenSkill.has(key)) continue;
        seenSkill.add(key);
        const active = composer.combat?.kind === "Skill"
          && composer.combat.skillInstanceId === candidate.skillInstanceId
          && composer.combat.skillOrderInstanceId === candidate.skillOrderInstanceId
          && (composer.combat.targetUnitId ?? null) === targetId;
        const effectWord = skill?.effect === "Heal" ? "治疗" : "伤害";
        const skillLabel = skill ? `${skill.name}（${effectWord} ${skill.value} · 射程 ${skill.range}）` : "主动技能";
        const orderInfo = findSkillOrderInstance(combatCtx.view, candidate.skillInstanceId, candidate.skillOrderInstanceId);
        const planLabel = orderInfo?.order ? ` · 订单需求 ${orderInfo.order.totalJars} Jar · 触发 Lv.${orderInfo.order.resolvedLevel}` : "";
        const choiceLabel = `技能·${skillLabel}（订单 ${candidate.skillOrderInstanceId ?? "-"}${planLabel}）`;
        const label = targetId == null ? choiceLabel : `${choiceLabel} → ${unitLabelFor(targetId, combatCtx.view)}`;
        combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Skill" data-skill-instance="${htmlEscape(candidate.skillInstanceId ?? "")}" data-skill-plan="${htmlEscape(candidate.skillOrderInstanceId ?? "")}" data-order-id="${candidate.optionId ?? ""}" data-order-version="${htmlEscape(candidate.optionVersion ?? "")}"${targetId != null ? ` data-combat-target="${targetId}"` : ""}${disabled}>${htmlEscape(label)}</button>`;
      }
    }
  
    const steps = buildComposerSteps(composer);
    const canSubmit = !battleUi.syncing && !battleUi.submitting && !battleUi.error
      && (steps.length === 0 || Boolean(state.planPreview?.accepted));
    const historyDisabled = battleUi.history.length === 0 || battleUi.syncing || battleUi.submitting ? " disabled" : "";
    panel.innerHTML = `<div class="action-card">
      <div class="action-unit-row">
        <div><span class="who">${htmlEscape(roleText)}</span>
          <span class="meta">${sideLabel(pendingUnit.side)} · 格位 ${branchActor.cell} · HP ${branchActor.hp}/${branchActor.maxHp} · 当前 ${htmlEscape(branchWeapon)} · 行动条 ${branchActor.progress}/${branchActor.tickTarget}</span>
        </div>
        <span class="pill accent">两把行动锁</span>
      </div>
      <div class="lock-group">
        <div class="lock-title"><span>① 执行顺序</span><span class="sub">两把锁都占用时决定先后；只占一把时无影响</span></div>
        <div class="option-row">${orderButtons}</div>
      </div>
      <div class="lock-group">
        <div class="lock-title"><span>② 整备锁（至多一项）</span><span class="sub">位置交换 / 空位移动 / 换武器三选一；也可直接点击战场高亮目标</span></div>
        <div class="option-row">${prepHtml}</div>
      </div>
      <div class="lock-group">
        <div class="lock-title"><span>③ 交战锁（至多一项）</span><span class="sub">攻击 / 技能互斥；技能由其技能实例的订单槽交付触发</span></div>
        <div class="option-row">${combatHtml}</div>
      </div>
      ${extensionHtml ? `<div class="lock-group"><div class="lock-title"><span>扩展能力端口</span><span class="sub">由 Authority 提供；保留原始 action id 并直接转发候选参数</span></div><div class="option-row">${extensionHtml}</div></div>` : ""}
      ${renderPreviewBox()}
      <div class="draft-actions">
        <button type="button" class="btn subtle" id="undoDraftBtn"${historyDisabled}>撤销草稿改动</button>
        <button type="button" class="btn subtle" id="resetDraftBtn"${battleUi.syncing || battleUi.submitting ? " disabled" : ""}>清空草稿</button>
        <button type="button" class="btn primary" id="submitPlanBtn"${canSubmit ? "" : " disabled"}>${battleUi.submitting ? "提交中…" : "提交行动 · 结算"}</button>
        <span class="muted small">当前草稿：${htmlEscape(describeComposer(composer))}</span>
      </div>
    </div>`;
  }

  return { renderBattleWorkspace, renderHeader, renderBoard, renderResultPanel, renderSideSummary, renderBattleHandoff, renderTelemetry, renderPreviewBox, renderActionPanel, resetComposerState, resetBattleRuntime, syncBattleTurnFromState, composerPrepStep, composerCombatStep, buildComposerSteps, pushComposerHistory, baseContext, prepOptionContext, combatOptionContext, describeComposer, describeComposerStep, describeComposerError };
}
