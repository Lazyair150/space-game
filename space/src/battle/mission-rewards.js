/**
 * Pure mission reward manifest projection.
 *
 * This module prepares deterministic, idempotency-keyed claims after a
 * successful Mission Outcome. It never grants inventory, writes persistence,
 * or performs external side effects.
 */

const REWARD_KINDS = new Set(['currency', 'unlock', 'capacity']);

function frozenResult(state, reason, claims = []) {
  return Object.freeze({
    state,
    reason,
    claims: Object.freeze(claims.map((claim) => Object.freeze(claim))),
  });
}

function nonEmpty(value) {
  return typeof value === 'string' && value.trim().length > 0 && value === value.trim();
}

function validReward(reward, seenIds) {
  if (!reward || !nonEmpty(reward.id) || seenIds.has(reward.id)
    || !REWARD_KINDS.has(reward.kind) || !nonEmpty(reward.targetId)) return false;
  if (reward.kind === 'unlock') return reward.quantity === undefined;
  return Number.isInteger(reward.quantity) && reward.quantity > 0;
}

export function projectMissionRewards(missionId, outcome, definitions = []) {
  if (!nonEmpty(missionId)) return frozenResult('unsupported', 'mission-id-invalid');
  if (!outcome || !['active', 'success', 'failure', 'unsupported'].includes(outcome.state)) {
    return frozenResult('unsupported', 'mission-outcome-invalid');
  }
  if (outcome.state === 'unsupported') return frozenResult('unsupported', 'mission-outcome-unsupported');
  if (outcome.state === 'active') return frozenResult('pending', 'mission-not-terminal');
  if (outcome.state === 'failure') return frozenResult('none', 'mission-failed');
  if (!Array.isArray(definitions)) return frozenResult('unsupported', 'reward-definitions-invalid');
  if (definitions.length === 0) return frozenResult('none', 'no-rewards-authored');

  const seenIds = new Set();
  if (!definitions.every((reward) => {
    const valid = validReward(reward, seenIds);
    if (valid) seenIds.add(reward.id);
    return valid;
  })) return frozenResult('unsupported', 'reward-definition-unsupported');

  const claims = definitions.map((reward) => ({
    id: reward.id,
    claimId: `${missionId}:${reward.id}`,
    kind: reward.kind,
    targetId: reward.targetId,
    ...(reward.quantity !== undefined ? { quantity: reward.quantity } : {}),
  }));
  return frozenResult('ready', 'success-rewards-ready', claims);
}
