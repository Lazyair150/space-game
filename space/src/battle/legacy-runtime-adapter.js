import { LEGACY_SCENARIO_SCHEMA } from './legacy-scenario.js';
import { createTerrainBoard } from './terrain-domain.js';

/**
 * Adapts validated legacy scenario content to the current Space battle entity
 * shape. It only maps explicitly authored weapon definitions; it does not
 * invent defaults or translate charge/heat to V3 liquids.
 */
export function createLegacyRuntimeOptions(scenario, {
  battleId = scenario?.scenarioId ?? 'legacy-battle',
  roundLength,
  pulseTimes,
  kMax,
} = {}) {
  if (scenario?.schema !== LEGACY_SCENARIO_SCHEMA) {
    throw new TypeError('Unsupported legacy scenario schema.');
  }
  if (!Number.isInteger(roundLength) || roundLength <= 0
    || !Array.isArray(pulseTimes) || pulseTimes.length === 0
    || !Number.isInteger(kMax) || kMax < 0) {
    throw new TypeError('Legacy Runtime adapter requires explicit roundLength, pulseTimes and kMax.');
  }
  const terrainBoard = createTerrainBoard({
    id: `${scenario.scenarioId}:terrain`,
    cells: scenario.terrain.map((row) => row.map((cell) => ({
      id: cell.id,
      kind: cell.kind,
      blocksMovement: cell.blocksMovement,
      blocksLineOfSight: cell.blocksLineOfSight,
      resourceEffects: {
        charge: cell.resourceEffects?.chargePerTurn ?? 0,
        heat: cell.resourceEffects?.heatPerTurn ?? 0,
      },
      effects: cell.effects ?? [],
    }))),
  });
  const ships = scenario.units.filter((unit) => unit.alive).map((unit) => {
    const hull = Math.max(1, unit.hull ?? unit.maxHull ?? 1);
    const maxHull = Math.max(hull, unit.maxHull ?? hull);
    return {
      id: unit.id,
      team: unit.faction === 'player' ? 'A' : 'B',
      hull,
      maxHull,
      shield: 0,
      maxShield: 0,
      position: { ...unit.position },
      weapon: unit.weapon ? { ...unit.weapon } : null,
      stability: unit.stability,
      maxStability: unit.maxStability,
      resources: { ...unit.resources },
      movement: unit.movement,
      vision: unit.vision,
      legacyKind: unit.legacyKind,
      mode: unit.form,
      skillIds: [...unit.skillIds],
      tacticalState: structuredClone(unit.tacticalState),
    };
  });
  if (ships.length < 2 || !ships.some((ship) => ship.team === 'A') || !ships.some((ship) => ship.team === 'B')) {
    throw new TypeError('Legacy battle requires at least one living player unit and one living enemy unit.');
  }
  return {
    battleId, ships, terrainBoard, roundLength, pulseTimes: [...pulseTimes], kMax,
    objectives: structuredClone(scenario.objectives ?? []),
    missionOutcomePolicy: scenario.missionOutcomePolicy == null ? null : structuredClone(scenario.missionOutcomePolicy),
    missionRewards: structuredClone(scenario.missionRewards ?? []),
    missionOwnerTeam: scenario.missionOwnerTeam ?? 'A',
    scenarioMetadata: {
      scenarioId: scenario.scenarioId,
      missionId: scenario.missionId ?? scenario.scenarioId,
      seed: scenario.seed,
      provenance: structuredClone(scenario.provenance ?? null),
      stats: structuredClone(scenario.stats ?? {}),
    },
  };
}
