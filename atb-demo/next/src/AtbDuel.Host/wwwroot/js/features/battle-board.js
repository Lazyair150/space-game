// Battlefield projection: workspace layout, match header, board cells and result panel.
export function createBattleBoardFeature(dependencies) {
  const { $, getBattleActiveTab, getState, getMetaInfo, getApiVersion, getLastSeed, statusLabels, isPublicView, sideLabel, updatePublicViewControl, updateMetaDisplay, getBattleUi, prepOptionContext, combatOptionContext, isAwaitingHandoff, htmlEscape, roleDisplayName, weaponName } = dependencies;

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
    const combatCandidates = combatOptionContext().candidates ?? [];
    const combatPositionActions = new Map(combatCandidates
      .filter((candidate) => candidate.targetPositionId
        && (candidate.actionId === "combat.attack" || candidate.actionId === "combat.use_skill"))
      .map((candidate) => [candidate.targetPositionId, candidate]));
    const composer = getBattleUi().composer;
    const selectedCombatCandidate = combatCandidates.find((candidate) => {
      const anchor = candidate.targetPositionId ?? null;
      if (composer.combat?.kind === "Attack" && candidate.actionId === "combat.attack") {
        return (candidate.targetUnitId ?? null) === (composer.combat.targetUnitId ?? null)
          && anchor === (composer.combat.targetPositionId ?? null);
      }
      if (composer.combat?.kind === "Skill" && candidate.actionId === "combat.use_skill") {
        return candidate.skillInstanceId === composer.combat.skillInstanceId
          && candidate.skillOrderInstanceId === composer.combat.skillOrderInstanceId
          && (candidate.targetUnitId ?? null) === (composer.combat.targetUnitId ?? null)
          && anchor === (composer.combat.targetPositionId ?? null);
      }
      return false;
    });
    const explanation = getState().targetingExplanation ?? null;
    const positionById = new Map(positions.map((position) => [position.id, position]));
    const coverCells = new Set(selectedCombatCandidate?.patternCells ?? explanation?.patternCells ?? []);
    const centerCell = positionById.get(selectedCombatCandidate?.targetPositionId)?.cell ?? null;
    const rayCells = new Set(explanation?.rayCells ?? []);
    const blockerUnitId = explanation?.blockerUnitId ?? null;
    const blockedUnitIds = new Set(explanation?.blockedUnitIds ?? []);
    const legalUnitIds = new Set(explanation?.legalUnitIds ?? []);
    const canChoosePosition = battle.pendingUnitId != null
      && getState().view.status === "Active"
      && !isAwaitingHandoff()
      && !getBattleUi().syncing && !getBattleUi().submitting;
    const patternButton = (action) => {
      if (!action) return "";
      const coverage = action.patternCells?.length
        ? `（覆盖 ${action.patternCells.length} 格${action.targetUnitId == null ? " · 群体/随机由服务端逐段裁决" : ""}）`
        : "";
      return `<button type="button" class="position-action pattern" data-combat-position="${htmlEscape(action.targetPositionId)}" data-combat-action="${htmlEscape(action.actionId)}"${action.targetUnitId != null ? ` data-combat-target="${action.targetUnitId}"` : ""}${action.skillInstanceId ? ` data-skill-instance="${htmlEscape(action.skillInstanceId)}" data-skill-plan="${htmlEscape(action.skillOrderInstanceId ?? "")}" data-order-id="${action.optionId ?? ""}" data-order-version="${htmlEscape(action.optionVersion ?? "")}"` : ""}>${action.actionId === "combat.use_skill" ? "以此格施放技能" : "以此格为攻击中心"}${coverage}</button>`;
    };
    const cellSpatialClass = (cell) => [
      coverCells.has(cell) ? "pattern-cover" : "",
      centerCell === cell ? "pattern-target" : "",
      rayCells.has(cell) ? "ray-cell" : "",
    ].filter(Boolean).join(" ");
    const spatialHint = (cell) => centerCell === cell ? "中心格"
      : coverCells.has(cell) ? "覆盖格"
        : rayCells.has(cell) ? "射线经过" : "";
    const parts = [];
    for (const position of positions) {
      const cell = position.cell;
      const unit = battle.units.find((item) => item.cell === cell);
      const sideClass = position.side === "Player1" ? "side1" : "side0";
      if (!unit) {
        const action = canChoosePosition ? positionActions.get(position?.id) : null;
        const actionButton = action
          ? `<button type="button" class="position-action move" data-board-position="${htmlEscape(action.targetPositionId)}">移动到此空位</button>`
          : patternButton(canChoosePosition ? combatPositionActions.get(position.id) : null);
        const hint = spatialHint(cell);
        parts.push(`<div class="cell ${sideClass} empty ${action ? "position-target move-target" : ""} ${cellSpatialClass(cell)}" data-position-id="${htmlEscape(position?.id ?? "")}"><span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? "—")}</span><span>空位</span>${hint ? `<span class="spatial-hint">${hint}</span>` : ""}${actionButton}</div>`);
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
      if (blockerUnitId === unit.unitId) badges.push(`<span class="badge warn">阻挡射线</span>`);
      if (blockedUnitIds.has(unit.unitId)) badges.push(`<span class="badge danger">受阻·不可选</span>`);
      else if (legalUnitIds.has(unit.unitId) && !explanation?.blockedUnitIds?.includes(unit.unitId)) badges.push(`<span class="badge good">可命中</span>`);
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
        : patternButton(canChoosePosition ? combatPositionActions.get(position.id) : null);
      const hint = spatialHint(cell);
      parts.push(`<div class="cell ${sideClass} ${pending ? "pending" : ""} ${positionAction ? "position-target swap-target" : ""} ${cellSpatialClass(cell)}" data-position-id="${htmlEscape(position?.id ?? unit.positionId ?? "")}">
        <span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? unit.positionId ?? "")}${hint ? ` · ${hint}` : ""}</span>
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

  return { renderBattleWorkspace, renderHeader, renderBoard, renderResultPanel };
}
