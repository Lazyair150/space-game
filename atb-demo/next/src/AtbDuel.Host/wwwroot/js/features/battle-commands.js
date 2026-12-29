// Battle commands: intents, draft lifecycle, composer synchronization and auto-tick control.

const DRAFT_REJECT_LABELS = {
  SessionNotActive: "会话不在可行动状态",
  NoPendingActor: "当前没有待行动单位",
  NotYourTurn: "还没有轮到你",
  DraftNotOpen: "草稿不存在或已失效",
  DraftNotOwned: "这不是你的草稿",
  InvalidDepth: "回退位置无效",
  MalformedStep: "行动步骤无效",
  SeatNotBound: "座位未绑定",
  NotAuthorized: "未授权这样做",
  MalformedRequest: "草稿请求格式无效",
  UnknownOperation: "未知的草稿操作",
  EmptyDraft: "空草稿不能确认",
};

export function rejectDescription(reject, actionReject) {
  const rejectText = reject ? String(reject) : "Rejected";
  if (!actionReject) return rejectText;
  const step = actionReject.stepIndex >= 0 ? `（步骤 ${actionReject.stepIndex + 1}）` : "";
  return `${rejectText} / ${actionReject.code}${step}`;
}

export function createBattleCommands(dependencies) {
  const { getState, setState, getBusy, setBusy, battleUi, render, renderActionPanel, updateBattleControls, isPublicView, isAwaitingHandoff, cancelAutoTick, resetComposerState, buildComposerSteps, describeComposerError, pushComposerHistory, prepOptionContext, requestJson, API, setNotice } = dependencies;
  const stateRef = { get value() { return getState(); } };
  const busySlot = { get value() { return getBusy(); }, set value(next) { setBusy(next); } };
  let pendingIntentCommand = null;

  function createCommandId() {
    if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID();
    return `web-${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
  }

  async function requestIntent(payload) {
    const fingerprint = JSON.stringify(payload ?? {});
    if (!pendingIntentCommand || pendingIntentCommand.fingerprint !== fingerprint) {
      pendingIntentCommand = { fingerprint, commandId: createCommandId() };
    }
    const commandId = pendingIntentCommand.commandId;
    try {
      const result = await requestJson(API.intent, { ...payload, commandId });
      if (pendingIntentCommand?.commandId === commandId) pendingIntentCommand = null;
      return result;
    } catch (error) {
      // Keep the key after transport failure: the server may have committed before the
      // connection broke, so an identical user retry must resolve to the same acknowledgement.
      throw error;
    }
  }

async function submitIntent(payload) {
  if (busySlot.value || isPublicView()) return;
  busySlot.value = true;
  try {
    const result = await requestIntent(payload);
    setState(result.state);
    render();
    if (!result.ack.accepted) {
      setNotice(`意图被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}`);
    } else {
      setNotice("");
    }
  } catch (error) {
    setNotice("请求失败：" + error.message);
  } finally {
    busySlot.value = false;
    updateBattleControls();
  }
}

async function submitDraft(payload) {
  if (busySlot.value || isPublicView()) return null;
  busySlot.value = true;
  try {
    const result = await requestJson(API.draft, payload);
    setState(result.state);
    render();
    if (result.reject) {
      const label = DRAFT_REJECT_LABELS[result.reject] ?? String(result.reject);
      const action = result.actionReject?.code ? ` / ${rejectDescription(null, result.actionReject)}` : "";
      setNotice(`草稿被拒绝：${label}（${result.reject}）${action}`);
    } else if (result.ack && !result.ack.accepted) {
      setNotice(`确认被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}（草稿仍保留）`);
    } else if (!result.accepted) {
      setNotice(`草稿被拒绝：${rejectDescription(null, result.actionReject)}`);
    } else {
      setNotice("");
    }
    return result;
  } catch (error) {
    setNotice("草稿请求失败：" + error.message);
    return null;
  } finally {
    busySlot.value = false;
    updateBattleControls();
  }
}

async function syncComposer() {
  if (!stateRef.value?.view || stateRef.value.view.status !== "Active" || stateRef.value.preparation || isAwaitingHandoff()) return;
  if (battleUi.syncing) return;
  const token = ++battleUi.syncingToken;
  battleUi.syncing = true;
  battleUi.error = null;
  const steps = buildComposerSteps();
  try {
    if (steps.length === 0) {
      if (stateRef.value.draft && stateRef.value.draft.depth > 0) {
        const rolled = await requestJson(API.draft, {
          operation: "Rollback",
          draftId: stateRef.value.draft.draftId,
          depth: 0,
        });
        if (token !== battleUi.syncingToken) return;
        if (rolled?.state) setState(rolled.state);
      }
      battleUi.afterFirstContext = null;
      return;
    }
    if (!stateRef.value.draft?.draftId) {
      const opened = await requestJson(API.draft, { operation: "Open" });
      if (token !== battleUi.syncingToken) return;
      if (!opened?.accepted || !opened.state?.draft?.draftId) {
        battleUi.error = opened?.reject ?? { code: "DraftUnavailable" };
        return;
      }
      setState(opened.state);
    }
    const draftId = stateRef.value.draft.draftId;
    battleUi.draftId = draftId;
    if ((stateRef.value.draft.depth ?? 0) > 0) {
      const rolled = await requestJson(API.draft, { operation: "Rollback", draftId, depth: 0 });
      if (token !== battleUi.syncingToken) return;
      if (rolled?.state) setState(rolled.state);
    }
    battleUi.afterFirstContext = null;
    for (let i = 0; i < steps.length; i++) {
      const result = await requestJson(API.draft, {
        operation: "AppendStep",
        draftId,
        step: steps[i],
      });
      if (token !== battleUi.syncingToken) return;
      if (result?.state) setState(result.state);
      if (!result?.accepted) {
        battleUi.error = result?.actionReject ?? result?.reject ?? { code: "Rejected" };
        return;
      }
      if (i === 0) {
        battleUi.afterFirstContext = {
          candidates: result.state?.availableActions ?? [],
          view: result.state?.draft?.view ?? result.state?.view ?? null,
        };
      }
    }
  } catch (error) {
    if (token === battleUi.syncingToken) {
      battleUi.error = { code: "NetworkError", detail: error.message };
    }
  } finally {
    if (token === battleUi.syncingToken) {
      battleUi.syncing = false;
      render();
    }
  }
}

async function submitComposer() {
  if (battleUi.submitting || battleUi.syncing || !stateRef.value?.view || stateRef.value.view.status !== "Active") return;
  const steps = buildComposerSteps();
  battleUi.submitting = true;
  renderActionPanel();
  try {
    if (steps.length === 0) {
      const result = await requestIntent({ kind: "SubmitPlan", plan: { steps: [] } });
      if (result?.state) setState(result.state);
      if (!result?.ack?.accepted) {
        setNotice(`行动被拒绝：${rejectDescription(result?.ack?.reject, result?.ack?.actionReject)}`);
        return;
      }
      resetComposerState();
      setNotice("");
      return;
    }
    if (battleUi.error) {
      setNotice(`当前草稿预计不可提交：${describeComposerError(battleUi.error)}`);
      return;
    }
    if (stateRef.value.planPreview && !stateRef.value.planPreview.accepted) {
      setNotice(`当前草稿预计不可提交：${stateRef.value.planPreview.reject?.code ?? "Rejected"}`);
      return;
    }
    if (!stateRef.value.draft?.draftId) return;
    const result = await requestJson(API.draft, {
      operation: "Confirm",
      draftId: stateRef.value.draft.draftId,
    });
    if (result?.state) setState(result.state);
    if (!result?.accepted) {
      const ack = result?.ack;
      setNotice(`行动被拒绝：${rejectDescription(ack?.reject, ack?.actionReject)}（草稿仍保留）`);
      return;
    }
    resetComposerState();
    setNotice("");
  } catch (error) {
    setNotice(`提交行动失败：${error.message}`);
  } finally {
    battleUi.submitting = false;
    render();
  }
}

async function submitExtensionCandidate(candidate) {
  if (!candidate?.actionId || busySlot.value || isPublicView()) return;
  const previousRevision = stateRef.value?.view?.battle?.revision;
  const step = {
    actionId: candidate.actionId,
    targetUnitId: candidate.targetUnitId ?? null,
    targetPositionId: candidate.targetPositionId ?? null,
    optionId: candidate.optionId ?? null,
    optionVersion: candidate.optionVersion ?? null,
    skillInstanceId: candidate.skillInstanceId ?? null,
    skillOrderInstanceId: candidate.skillOrderInstanceId ?? null,
  };
  await submitIntent({ kind: "SubmitPlan", plan: { steps: [step] } });
  if (stateRef.value?.view?.battle?.revision !== previousRevision) {
    resetComposerState();
    render();
  }
}

function onActionPanelClick(event) {
  if (isPublicView()) return;
  const target = event.target;
  const button = target?.closest?.("button");
  if (!button || button.disabled) return;
  if (battleUi.syncing || battleUi.submitting) return;
  if (button.id === "undoDraftBtn") {
    if (!battleUi.history.length) return;
    battleUi.composer = battleUi.history.pop();
    void syncComposer();
    return;
  }
  if (button.id === "resetDraftBtn") {
    pushComposerHistory();
    battleUi.composer = { order: battleUi.composer.order, prep: null, combat: null };
    void syncComposer();
    return;
  }
  if (button.id === "submitPlanBtn") {
    void submitComposer();
    return;
  }
  if (button.dataset.extensionAction != null) {
    const candidate = battleUi.extensionCandidates?.[Number(button.dataset.extensionAction)];
    if (!candidate?.actionId) return;
    void submitExtensionCandidate(candidate);
    return;
  }
  const composer = battleUi.composer;
  if (button.dataset.actionOrder) {
    const value = button.dataset.actionOrder;
    if (composer.order === value) return;
    pushComposerHistory();
    composer.order = value;
    void syncComposer();
    return;
  }
  if (button.dataset.prepKind) {
    const kind = button.dataset.prepKind;
    const targetPositionId = kind === "Swap" ? button.dataset.prepPosition : null;
    const targetId = kind === "Swap" && button.dataset.prepTarget != null ? Number(button.dataset.prepTarget) : null;
    const current = composer.prep;
    if (kind === "None" ? current == null : current?.kind === kind
        && (current?.targetUnitId ?? null) === targetId
        && (current?.targetPositionId ?? null) === targetPositionId) return;
    pushComposerHistory();
    composer.prep = kind === "None" ? null : { kind, targetUnitId: targetId, targetPositionId };
    void syncComposer();
    return;
  }
  if (button.dataset.combatKind) {
    const kind = button.dataset.combatKind;
    const targetId = (kind === "Attack" || kind === "Skill")
      && button.dataset.combatTarget !== undefined && button.dataset.combatTarget !== ""
      ? Number(button.dataset.combatTarget)
      : null;
    const targetPositionId = (kind === "Attack" || kind === "Skill") && button.dataset.combatPosition
      ? button.dataset.combatPosition
      : null;
    const current = composer.combat;
    const same = kind === "None"
      ? current == null
      : current?.kind === kind
        && (current?.targetUnitId ?? null) === targetId
        && (current?.targetPositionId ?? null) === targetPositionId
        && (kind !== "Skill" || (current?.skillInstanceId === button.dataset.skillInstance
          && current?.skillOrderInstanceId === button.dataset.skillPlan
          && current?.optionId === Number(button.dataset.orderId)
          && current?.optionVersion === button.dataset.orderVersion));
    if (same) return;
    pushComposerHistory();
    if (kind === "None") composer.combat = null;
    else if (kind === "Skill") {
      composer.combat = {
        kind,
        targetUnitId: targetId,
        targetPositionId,
        skillInstanceId: button.dataset.skillInstance ?? "",
        skillOrderInstanceId: button.dataset.skillPlan ?? "",
        optionId: Number(button.dataset.orderId),
        optionVersion: button.dataset.orderVersion ?? "",
      };
    } else composer.combat = { kind, targetUnitId: targetId, targetPositionId };
    void syncComposer();
  }
}

function onBoardClick(event) {
  if (isPublicView()) return;
  const target = event.target?.closest?.("[data-board-position], [data-combat-position]");
  if (!target || battleUi.syncing || battleUi.submitting) return;
  const positionId = target.dataset.boardPosition ?? target.dataset.combatPosition;
  const combatPositionId = target.dataset.combatPosition;
  if (combatPositionId) {
    const actionId = target.dataset.combatAction ?? "combat.attack";
    const current = battleUi.composer.combat;
    if (current?.kind === (actionId === "combat.use_skill" ? "Skill" : "Attack")
        && current.targetPositionId === combatPositionId
        && (current.skillInstanceId ?? "") === (target.dataset.skillInstance ?? "")
        && (current.skillOrderInstanceId ?? "") === (target.dataset.skillPlan ?? "")) return;
    pushComposerHistory();
    if (actionId === "combat.use_skill") {
      battleUi.composer.combat = {
        kind: "Skill",
        targetUnitId: target.dataset.combatTarget !== undefined && target.dataset.combatTarget !== ""
          ? Number(target.dataset.combatTarget)
          : null,
        targetPositionId: combatPositionId,
        skillInstanceId: target.dataset.skillInstance ?? "",
        skillOrderInstanceId: target.dataset.skillPlan ?? "",
        optionId: Number(target.dataset.orderId),
        optionVersion: target.dataset.orderVersion ?? "",
      };
    } else {
      battleUi.composer.combat = {
        kind: "Attack",
        targetUnitId: target.dataset.combatTarget !== undefined && target.dataset.combatTarget !== ""
          ? Number(target.dataset.combatTarget)
          : null,
        targetPositionId: combatPositionId,
      };
    }
    void syncComposer();
    return;
  }
  const candidate = (prepOptionContext().candidates ?? []).find(item =>
    item.actionId === "prep.swap" && item.targetPositionId === positionId);
  if (!candidate) {
    setNotice("该位置已不再是当前角色的合法相邻目标，请查看最新战场状态。");
    return;
  }
  const current = battleUi.composer.prep;
  if (current?.kind === "Swap" && current.targetPositionId === positionId) return;
  pushComposerHistory();
  battleUi.composer.prep = {
    kind: "Swap",
    targetUnitId: candidate.targetUnitId ?? null,
    targetPositionId: positionId,
  };
  void syncComposer();
}

function scheduleAutoTick() {
  cancelAutoTick();
  updateBattleControls();
  const view = stateRef.value?.view;
  if (!stateRef.value || stateRef.value.preparation || !view || view.status !== "Active" || isPublicView()) return;
  if (isAwaitingHandoff()) return;
  if (view.battle.pendingUnitId != null) return;
  if (!battleUi.autoTick || battleUi.ticking || battleUi.submitting || battleUi.syncing) return;
  battleUi.timer = setTimeout(() => { void tickOnce(); }, battleUi.tickSpeed);
}

async function tickOnce(manual = false) {
  if (battleUi.ticking || battleUi.submitting || battleUi.syncing) return;
  const view = stateRef.value?.view;
  if (!stateRef.value || stateRef.value.preparation || !view || view.status !== "Active" || isPublicView()) return;
  if (view.battle.pendingUnitId != null || isAwaitingHandoff()) return;
  cancelAutoTick();
  // 点击单步推进控件表示用户明确要求手动推进时间；
  // 因此先暂停自动推进，避免本次渲染后再次自动安排推进。
  if (manual) battleUi.autoTick = false;
  battleUi.ticking = true;
  updateBattleControls();
  try {
    const result = await requestIntent({ kind: "AdvanceTick" });
    if (result?.state) setState(result.state);
    if (!result?.ack?.accepted) {
      setNotice(`推进被拒绝：${rejectDescription(result?.ack?.reject, result?.ack?.actionReject)}`);
      battleUi.autoTick = false;
    }
  } catch (error) {
    setNotice(`推进失败：${error.message}`);
    battleUi.autoTick = false;
  } finally {
    battleUi.ticking = false;
    render();
  }
}


function toggleAutoTick() {
  if (isPublicView()) return;
  battleUi.autoTick = !battleUi.autoTick;
  renderActionPanel();
  scheduleAutoTick();
}

function changeTickSpeed(value) {
  if (isPublicView()) return;
  const parsed = Number(value);
  battleUi.tickSpeed = Number.isFinite(parsed) && parsed > 0 ? parsed : 520;
  renderActionPanel();
  scheduleAutoTick();
}


  return { submitIntent, submitDraft, syncComposer, submitComposer, submitExtensionCandidate, onActionPanelClick, onBoardClick, scheduleAutoTick, tickOnce, toggleAutoTick, changeTickSpeed };
}
