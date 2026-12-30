// Action panel and server preview projection: command choices and read-only plan breakdown.
export function createBattlePreviewFeature(dependencies) {
  const { $, getState, getBattleUi, el, isPublicView, isAwaitingHandoff, htmlEscape, roleDisplayName, sideLabel, weaponName, unitLabelFor, prepOptionContext, combatOptionContext, baseContext, describePatternSummary, findSkillOrderInstance, buildComposerSteps, describeComposer, describeComposerStep, describeComposerError, lockSlotLabels, previewEffectDescription, describeDamagePanel, attackContributionRows, buildSkillTrace, describeTargetingExplanation, buildHitTimeline, describeDamageBreakdown } = dependencies;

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
      const combat = composer.combat;
      const selected = (combatCtx.candidates ?? []).find((candidate) => {
        const anchor = candidate.targetPositionId ?? null;
        if (combat?.kind === "Attack" && candidate.actionId === "combat.attack") {
          return (candidate.targetUnitId ?? null) === (combat.targetUnitId ?? null)
            && anchor === (combat.targetPositionId ?? null);
        }
        if (combat?.kind === "Skill" && candidate.actionId === "combat.use_skill") {
          return candidate.skillInstanceId === combat.skillInstanceId
            && candidate.skillOrderInstanceId === combat.skillOrderInstanceId
            && (candidate.targetUnitId ?? null) === (combat.targetUnitId ?? null)
            && anchor === (combat.targetPositionId ?? null);
        }
        return false;
      });
      const rows = attackContributionRows(actor, profile, selected?.skill ?? null);
      if (rows.length) {
        const trace = buildSkillTrace(state.events ?? [], selected?.skillInstanceId ?? null);
        const rowHtml = rows.map((row) => `<div class="contribution-row"><span>${htmlEscape(row.label)}</span><b>${htmlEscape(row.text)}</b></div>`).join("");
        lines.push(`<details class="attack-contribution" open><summary>攻击构成${selected?.skill ? ` · ${htmlEscape(selected.skill.name)} Lv.${selected.skill.level}` : " · 当前武器"}</summary>${rowHtml}${trace.length ? `<div class="muted small">该技能实例在本局已有 ${trace.length} 条订单/结算事件，可在事件时间线按实例 ID 追溯。</div>` : ""}</details>`);
      }
      const explanationText = describeTargetingExplanation(
        state.targetingExplanation,
        (id) => unitLabelFor(id, state.view ?? combatCtx.view));
      if (explanationText) {
        lines.push(`<div class="preview-line targeting-note"><b>射线解释（服务端权威）：</b>${htmlEscape(explanationText)}</div>`);
      }
    }
    const timelines = buildHitTimeline(state.events ?? [], (id) => unitLabelFor(id, state.view));
    if (timelines.length) {
      const latest = timelines[timelines.length - 1];
      lines.push(`<details class="hit-timeline"><summary>最近多段结算过程 · ${latest.segments.length} 段（按起因事件 #${latest.key}）</summary><ol>${latest.segments.map((segment) => `<li>${htmlEscape(segment.text)}</li>`).join("")}</ol></details>`);
    }
    const latestDamage = [...(state.events ?? [])].reverse().find((event) => event.kind === "DamageDealt" && Array.isArray(event.damageOutcomes));
    if (latestDamage) {
      lines.push(`<details class="settlement-detail"><summary>最近伤害结算链路 · 事件 #${latestDamage.sequence}</summary><pre>${htmlEscape(describeDamageBreakdown(latestDamage, weaponName))}</pre></details>`);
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
          detail = `<div class="muted small">预计（确定结果与随机候选集合分开表达）：${htmlEscape(stepPreview.effects.map(previewEffectDescription).join("；"))}</div>`;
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
        const anchorId = candidate.targetPositionId ?? null;
        const key = `attack:${targetId ?? "auto"}:${anchorId ?? "auto"}`;
        if (seen.has(key)) continue;
        seen.add(key);
        const active = composer.combat?.kind === "Attack"
          && (composer.combat.targetUnitId ?? null) === targetId
          && (composer.combat.targetPositionId ?? null) === anchorId;
        const anchorAttr = anchorId ? ` data-combat-position="${htmlEscape(anchorId)}"` : "";
        if (targetId == null && anchorId == null) {
          const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === pendingId);
          const mode = ownActor?.currentWeapon?.targetMode ?? "Single";
          const modeLabel = mode === "Random"
            ? "随机攻击（自动选取射程内目标）"
            : mode === "Group" ? "群体攻击（射程内全部敌人）" : "攻击";
          combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack"${disabled}>${modeLabel}</button>`;
        } else {
          const label = targetId != null
            ? `攻击 → ${htmlEscape(unitLabelFor(targetId, combatCtx.view))}`
            : `攻击 → 中心格 ${htmlEscape(anchorId)}`;
          const targetAttr = targetId != null ? ` data-combat-target="${targetId}"` : "";
          combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack"${targetAttr}${anchorAttr}${disabled}>${label}</button>`;
        }
      }
    }
    if (!skillCandidates.length) {
      combatHtml += `<span class="option-label">技能：当前武器无可用技能或无合法目标</span>`;
    } else {
      const seenSkill = new Set();
      for (const candidate of skillCandidates) {
        const targetId = candidate.targetUnitId ?? null;
        const anchorId = candidate.targetPositionId ?? null;
        const skill = candidate.skill;
        const key = `skill:${candidate.skillInstanceId ?? "?"}:${candidate.skillOrderInstanceId ?? "?"}:${targetId ?? "auto"}:${anchorId ?? "auto"}`;
        if (seenSkill.has(key)) continue;
        seenSkill.add(key);
        const active = composer.combat?.kind === "Skill"
          && composer.combat.skillInstanceId === candidate.skillInstanceId
          && composer.combat.skillOrderInstanceId === candidate.skillOrderInstanceId
          && (composer.combat.targetUnitId ?? null) === targetId
          && (composer.combat.targetPositionId ?? null) === anchorId;
        const effectWord = skill?.effect === "Heal" ? "治疗" : "伤害";
        const patternSummary = describePatternSummary(skill);
        const patternInfo = patternSummary ? ` · ${patternSummary}` : "";
        const skillLabel = skill ? `${skill.name}（${effectWord} ${skill.value} · 射程 ${skill.range}${patternInfo}）` : "主动技能";
        const orderInfo = findSkillOrderInstance(combatCtx.view, candidate.skillInstanceId, candidate.skillOrderInstanceId);
        const planLabel = orderInfo?.order ? ` · 订单需求 ${orderInfo.order.totalJars} Jar · 触发 Lv.${orderInfo.order.resolvedLevel}` : "";
        const choiceLabel = `技能·${skillLabel}（订单 ${candidate.skillOrderInstanceId ?? "-"}${planLabel}）`;
        const label = targetId != null
          ? `${choiceLabel} → ${unitLabelFor(targetId, combatCtx.view)}`
          : anchorId != null ? `${choiceLabel} → 中心格 ${anchorId}` : choiceLabel;
        const targetAttr = targetId != null ? ` data-combat-target="${targetId}"` : "";
        const anchorAttr = anchorId != null ? ` data-combat-position="${htmlEscape(anchorId)}"` : "";
        combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Skill" data-skill-instance="${htmlEscape(candidate.skillInstanceId ?? "")}" data-skill-plan="${htmlEscape(candidate.skillOrderInstanceId ?? "")}" data-order-id="${candidate.optionId ?? ""}" data-order-version="${htmlEscape(candidate.optionVersion ?? "")}"${targetAttr}${anchorAttr}${disabled}>${htmlEscape(label)}</button>`;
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

  return { renderPreviewBox, renderActionPanel };
}
