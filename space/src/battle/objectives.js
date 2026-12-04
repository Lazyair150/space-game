/**
 * Pure mission-objective projection.
 *
 * Objective definitions are immutable scenario content. Progress is rebuilt
 * from team-safe facts so the Presentation never inspects hidden hostile state.
 * This module deliberately has no Runtime, DOM, V3, or persistence dependency.
 */

const SUPPORTED_KINDS = new Set(['eliminate-faction']);

function validCount(value, fallback = 1) {
  return Number.isInteger(value) && value > 0 ? value : fallback;
}

function destroyedCountForFaction(faction, facts) {
  if (faction === 'enemy') {
    return facts.reduce((total, fact) => total
      + (fact?.kind === 'enemy.destroyed' && Number.isInteger(fact.count) && fact.count > 0 ? fact.count : 0), 0);
  }
  if (faction === 'player') {
    return facts.reduce((total, fact) => total
      + (fact?.kind === 'ship.destroyed' && Array.isArray(fact.ids) ? fact.ids.length : 0), 0);
  }
  return 0;
}

export function projectObjectives(definitions = [], facts = []) {
  if (!Array.isArray(definitions)) throw new TypeError('Objective definitions must be an array.');
  if (!Array.isArray(facts)) throw new TypeError('Objective facts must be an array.');
  return Object.freeze(definitions.map((definition) => {
    if (!definition || typeof definition.id !== 'string' || !definition.id.trim()) {
      throw new TypeError('Every objective requires a stable non-empty id.');
    }
    const requiredCount = validCount(definition.requiredCount);
    if (!SUPPORTED_KINDS.has(definition.kind) || !['enemy', 'player'].includes(definition.faction)) {
      return Object.freeze({
        ...definition,
        requiredCount,
        progress: 0,
        remaining: requiredCount,
        state: 'unsupported',
      });
    }
    const progress = Math.min(requiredCount, destroyedCountForFaction(definition.faction, facts));
    return Object.freeze({
      ...definition,
      requiredCount,
      progress,
      remaining: Math.max(0, requiredCount - progress),
      state: progress >= requiredCount ? 'completed' : 'active',
    });
  }));
}
