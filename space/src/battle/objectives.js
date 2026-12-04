/**
 * Pure mission-objective projection.
 *
 * Objective definitions are immutable scenario content. Progress is rebuilt
 * from team-safe facts; this module has no Runtime, DOM, V3, or persistence dependency.
 */

const SUPPORTED_KINDS = new Set(['eliminate-faction']);

function validCount(value) {
  return Number.isInteger(value) && value > 0;
}

function countForFact(faction, fact) {
  if (faction === 'enemy' && fact?.kind === 'enemy.destroyed'
    && Number.isInteger(fact.count) && fact.count > 0) return fact.count;
  if (faction === 'player' && fact?.kind === 'ship.destroyed' && Array.isArray(fact.ids)) {
    return fact.ids.length;
  }
  return 0;
}

function validateLeaf(definition) {
  return Boolean(definition && SUPPORTED_KINDS.has(definition.kind)
    && ['enemy', 'player'].includes(definition.faction) && validCount(definition.requiredCount));
}

function projectLeaf(definition, facts) {
  const requiredCount = validCount(definition.requiredCount) ? definition.requiredCount : 1;
  if (!validateLeaf(definition)) {
    return Object.freeze({
      ...definition, requiredCount, progress: 0, remaining: requiredCount, state: 'unsupported',
    });
  }
  const progress = Math.min(requiredCount, facts.reduce(
    (total, fact) => total + countForFact(definition.faction, fact), 0,
  ));
  return Object.freeze({
    ...definition,
    requiredCount,
    progress,
    remaining: Math.max(0, requiredCount - progress),
    state: progress >= requiredCount ? 'completed' : 'active',
  });
}

/**
 * A sequence consumes facts in order. A later stage cannot use facts that
 * occurred before its predecessor completed. Aggregate destruction facts can
 * be partially consumed, allowing one simultaneous destruction batch to
 * satisfy adjacent stages without exposing individual hostile identities.
 */
function projectSequence(definition, facts) {
  if (!Array.isArray(definition.stages) || definition.stages.length === 0) {
    return Object.freeze({ ...definition, progress: 0, requiredCount: 0, remaining: 0, state: 'unsupported', stages: Object.freeze([]) });
  }
  const ids = new Set();
  const validStages = definition.stages.every((stage) => {
    if (!stage || typeof stage.id !== 'string' || !stage.id.trim() || ids.has(stage.id) || !validateLeaf(stage)) return false;
    ids.add(stage.id);
    return true;
  });
  const totalRequired = definition.stages.reduce((sum, stage) => sum + (validCount(stage?.requiredCount) ? stage.requiredCount : 0), 0);
  if (!validStages) {
    return Object.freeze({
      ...definition, progress: 0, requiredCount: totalRequired, remaining: totalRequired,
      state: 'unsupported', stages: Object.freeze([]), activeStage: null,
    });
  }

  let factIndex = 0;
  let factConsumed = 0;
  let totalProgress = 0;
  let activeStage = null;
  const stages = definition.stages.map((stage) => {
    let progress = 0;
    while (factIndex < facts.length && progress < stage.requiredCount) {
      const factCount = countForFact(stage.faction, facts[factIndex]);
      const available = Math.max(0, factCount - factConsumed);
      if (available <= 0) {
        factIndex += 1;
        factConsumed = 0;
        continue;
      }
      const consumed = Math.min(available, stage.requiredCount - progress);
      progress += consumed;
      factConsumed += consumed;
      if (factConsumed >= factCount) {
        factIndex += 1;
        factConsumed = 0;
      }
    }
    const state = progress >= stage.requiredCount ? 'completed'
      : activeStage === null ? 'active' : 'locked';
    const projected = Object.freeze({
      ...stage, progress, remaining: stage.requiredCount - progress, state,
    });
    totalProgress += progress;
    if (state === 'active') activeStage = projected;
    return projected;
  });
  const completed = stages.every((stage) => stage.state === 'completed');
  return Object.freeze({
    ...definition,
    progress: totalProgress,
    requiredCount: totalRequired,
    remaining: Math.max(0, totalRequired - totalProgress),
    state: completed ? 'completed' : 'active',
    stages: Object.freeze(stages),
    activeStage,
    activeStageIndex: stages.findIndex((stage) => stage.state === 'active'),
  });
}

export function projectObjectives(definitions = [], facts = []) {
  if (!Array.isArray(definitions)) throw new TypeError('Objective definitions must be an array.');
  if (!Array.isArray(facts)) throw new TypeError('Objective facts must be an array.');
  return Object.freeze(definitions.map((definition) => {
    if (!definition || typeof definition.id !== 'string' || !definition.id.trim()) {
      throw new TypeError('Every objective requires a stable non-empty id.');
    }
    return definition.kind === 'sequence'
      ? projectSequence(definition, facts)
      : projectLeaf(definition, facts);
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
