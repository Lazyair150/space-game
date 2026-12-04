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


/**
 * Build the durable, team-safe objective fact stream from the full internal
 * event history. Unlike the HUD CombatLog, this stream is not window-truncated.
 */
export function projectObjectiveFacts(trace = [], roster = [], team) {
  if (!Array.isArray(trace) || !Array.isArray(roster)) {
    throw new TypeError('Objective trace and roster must be arrays.');
  }
  if (!['A', 'B'].includes(team)) throw new TypeError('Objective viewer team must be A or B.');
  const friendlyIds = new Set(roster.filter((ship) => ship.team === team).map((ship) => ship.id));
  const hostileIds = new Set(roster.filter((ship) => ship.team !== team).map((ship) => ship.id));
  const seenFriendly = new Set();
  const seenHostile = new Set();
  const facts = [];
  for (const event of trace) {
    if (event?.kind !== 'ship.destroyed' || !Array.isArray(event.ids)) continue;
    const destroyedIds = [...new Set(event.ids)];
    const friendly = destroyedIds.filter((id) => friendlyIds.has(id) && !seenFriendly.has(id));
    const hostile = destroyedIds.filter((id) => hostileIds.has(id) && !seenHostile.has(id));
    friendly.forEach((id) => seenFriendly.add(id));
    hostile.forEach((id) => seenHostile.add(id));
    if (friendly.length > 0) facts.push({ kind: 'ship.destroyed', ids: Object.freeze(friendly), btu: event.btu });
    if (hostile.length > 0) facts.push({ kind: 'enemy.destroyed', count: hostile.length, btu: event.btu });
  }
  return Object.freeze(facts.map((fact) => Object.freeze(fact)));
}
