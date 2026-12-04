/**
 * Pure Mission Outcome evaluator.
 *
 * Evaluates authored objective references only. It deliberately does not
 * inspect BattleRuntime combat results, issue rewards, transition missions,
 * persist state, or call V3.
 */

function frozenOutcome(state, reason, objectiveIds = []) {
  return Object.freeze({
    state,
    reason,
    objectiveIds: Object.freeze([...objectiveIds]),
  });
}

function validIds(value) {
  return Array.isArray(value) && value.length > 0
    && value.every((id) => typeof id === 'string' && id.trim().length > 0)
    && new Set(value).size === value.length;
}

function isTerminal(outcome) {
  return outcome?.state === 'success' || outcome?.state === 'failure';
}

export function evaluateMissionOutcome(policy, objectives = [], previousOutcome = null) {
  if (isTerminal(previousOutcome)) {
    return frozenOutcome(previousOutcome.state, previousOutcome.reason ?? 'terminal', previousOutcome.objectiveIds ?? []);
  }
  if (policy == null) return frozenOutcome('unsupported', 'policy-missing');
  if (!Array.isArray(objectives)) throw new TypeError('Mission objectives must be an array.');

  const success = policy?.success;
  const failure = policy?.failure ?? null;
  if (!success || !['all', 'any'].includes(success.mode) || !validIds(success.objectiveIds)
    || (failure !== null && !validIds(failure.objectiveIds))) {
    return frozenOutcome('unsupported', 'policy-invalid');
  }

  const byId = new Map();
  for (const objective of objectives) {
    if (!objective || typeof objective.id !== 'string' || !objective.id.trim() || byId.has(objective.id)) {
      return frozenOutcome('unsupported', 'objective-set-invalid');
    }
    byId.set(objective.id, objective);
  }

  const referencedIds = [...success.objectiveIds, ...(failure?.objectiveIds ?? [])];
  for (const id of referencedIds) {
    const objective = byId.get(id);
    if (!objective) return frozenOutcome('unsupported', 'objective-reference-missing', [id]);
    if (objective.state === 'unsupported') {
      return frozenOutcome('unsupported', 'objective-reference-unsupported', [id]);
    }
    if (!['active', 'locked', 'completed'].includes(objective.state)) {
      return frozenOutcome('unsupported', 'objective-state-invalid', [id]);
    }
  }

  const failedIds = (failure?.objectiveIds ?? [])
    .filter((id) => byId.get(id).state === 'completed');
  if (failedIds.length > 0) return frozenOutcome('failure', 'failure-condition-met', failedIds);

  const successMatches = success.objectiveIds
    .filter((id) => byId.get(id).state === 'completed');
  const successMet = success.mode === 'all'
    ? successMatches.length === success.objectiveIds.length
    : successMatches.length > 0;
  if (successMet) return frozenOutcome('success', 'success-condition-met', successMatches);
  return frozenOutcome('active', 'conditions-pending');
}
