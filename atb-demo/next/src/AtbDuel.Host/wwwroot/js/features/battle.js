import { createBattleBoardFeature } from "./battle-board.js";
import { createBattlePreviewFeature } from "./battle-preview.js";
import { createBattleTelemetryFeature } from "./battle-telemetry.js";

// Battle feature composition root: wires battlefield, telemetry and action-preview
// sub-projections; all cross-feature state and queries are injected at the boundary.
export function createBattleFeature(dependencies) {
  const { $, getBattleActiveTab, getState, getMetaInfo, getApiVersion, getLastSeed, statusLabels, isPublicView, sideLabel, updatePublicViewControl, updateMetaDisplay, getBattleUi, isAwaitingHandoff, cancelAutoTick, htmlEscape, roleDisplayName, weaponName, el, sideName, orderStageLabel, eventLabels, conceptSlots, describeDamagePanel, lockSlotLabels, previewEffectDescription, unitLabelFor, findSkillOrderInstance, buildComposerSteps, baseContext, prepOptionContext, combatOptionContext, describeComposer, describeComposerStep, describeComposerError, describePatternSummary, attackContributionRows, buildHitTimeline, buildSkillTrace, describeDamageBreakdown, describeTargetingExplanation } = dependencies;

  const boardFeature = createBattleBoardFeature({
    $, getBattleActiveTab, getState, getMetaInfo, getApiVersion, getLastSeed, statusLabels,
    isPublicView, sideLabel, updatePublicViewControl, updateMetaDisplay, getBattleUi,
    prepOptionContext, combatOptionContext, isAwaitingHandoff, htmlEscape, roleDisplayName, weaponName,
  });
  const telemetryFeature = createBattleTelemetryFeature({
    $, getState, getMetaInfo, getLastSeed, el, htmlEscape, sideName, isPublicView, sideLabel,
    roleDisplayName, conceptSlots, eventLabels, orderStageLabel, isAwaitingHandoff, cancelAutoTick,
  });
  const previewFeature = createBattlePreviewFeature({
    $, getState, getBattleUi, el, isPublicView, isAwaitingHandoff, htmlEscape, roleDisplayName,
    sideLabel, weaponName, unitLabelFor, prepOptionContext, combatOptionContext, baseContext,
    describePatternSummary, findSkillOrderInstance, buildComposerSteps, describeComposer,
    describeComposerStep, describeComposerError, lockSlotLabels, previewEffectDescription,
    describeDamagePanel, attackContributionRows, buildSkillTrace, describeTargetingExplanation,
    buildHitTimeline, describeDamageBreakdown,
  });

  return {
    ...boardFeature,
    ...telemetryFeature,
    ...previewFeature,
  };
}
