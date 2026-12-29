// Battle command composition and turn-scoped draft state.
export function createBattleComposer(dependencies) {
  const { getBattleUi, getState, isPublicView, isAwaitingHandoff, cancelAutoTick, unitLabelFor } = dependencies;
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
      return { actionId: "combat.attack", targetUnitId: combat.targetUnitId ?? null, targetPositionId: combat.targetPositionId ?? null };
    }
    if (combat.kind === "Skill") {
      return {
        actionId: "combat.use_skill",
        targetUnitId: combat.targetUnitId ?? null,
        targetPositionId: combat.targetPositionId ?? null,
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
    const combatAnchor = composer.combat?.targetPositionId != null
      ? `→ 中心格 ${composer.combat.targetPositionId}`
      : null;
    if (composer.combat?.kind === "Attack") {
      combatText = composer.combat.targetUnitId != null
        ? `攻击→${unitLabelFor(composer.combat.targetUnitId)}`
        : combatAnchor ? `攻击${combatAnchor}` : "攻击（自动目标）";
    } else if (composer.combat?.kind === "Skill") {
      combatText = composer.combat.targetUnitId != null
        ? `技能→${unitLabelFor(composer.combat.targetUnitId)}`
        : combatAnchor ? `技能${combatAnchor}` : "技能（自动目标）";
    }
    return `${order}：${prepText}；${combatText}`;
  }

  function describeComposerStep(step) {
    if (!step) return "";
    if (step.actionId === "prep.switch") return "换武器";
    if (step.actionId === "prep.swap") return step.targetUnitId != null
      ? `换位 → ${unitLabelFor(step.targetUnitId)}`
      : `移动 → ${step.targetPositionId}`;
    const anchor = step.targetPositionId != null ? ` → 中心格 ${step.targetPositionId}` : "";
    if (step.actionId === "combat.attack") {
      return step.targetUnitId != null ? `攻击 → ${unitLabelFor(step.targetUnitId)}` : anchor ? `攻击${anchor}` : "攻击（自动目标）";
    }
    if (step.actionId === "combat.use_skill") {
      const target = step.targetUnitId != null ? ` → ${unitLabelFor(step.targetUnitId)}` : anchor || "（自动目标）";
      return `技能实例 ${step.skillInstanceId} · 订单 ${step.skillOrderInstanceId}${target}`;
    }
    return String(step.actionId ?? "");
  }

  const REJECT_TEXT = {
    PatternOutOfReach: "中心格超出射程，请重新选择锚点",
    PatternOutOfBounds: "攻击形式覆盖格超出战场边界，请移动中心格",
  };

  function describeComposerError(error) {
    if (!error) return "未知错误";
    if (typeof error === "string") return error;
    if (REJECT_TEXT[error.code]) return REJECT_TEXT[error.code];
    const head = [error.code, error.detail].filter(Boolean).join("：");
    const step = Number.isInteger(error.stepIndex) && error.stepIndex >= 0 ? `（步骤 ${error.stepIndex + 1}）` : "";
    return head ? `${head}${step}` : JSON.stringify(error);
  }
  return { resetComposerState, resetBattleRuntime, syncBattleTurnFromState, composerPrepStep, composerCombatStep, buildComposerSteps, pushComposerHistory, baseContext, prepOptionContext, combatOptionContext, describeComposer, describeComposerStep, describeComposerError };
}
