import { resolveSkills } from '../skills.js';

function coordinate(position) {
  if (!position) return null;
  if (Number.isInteger(position.x) && Number.isInteger(position.y)) {
    return { r: position.y, c: position.x };
  }
  if (Number.isInteger(position.r) && Number.isInteger(position.c)) {
    return { r: position.r, c: position.c };
  }
  return null;
}

function copyGrid(grid) {
  return Array.isArray(grid) ? grid.map((row) => row.map(Boolean)) : [];
}

function projectUnit(ship, metadata, { player = false } = {}) {
  const position = coordinate(ship.position);
  const resources = ship.resources ?? metadata?.resources ?? {};
  const skills = metadata?.skillIds ?? ship.skillIds ?? [];
  const tacticalState = ship.tacticalState ?? {};
  const lastKnown = coordinate(tacticalState.lastKnown);
  const unit = {
    id: ship.id,
    kind: player ? 'player' : (metadata?.legacyKind ?? 'drone'),
    name: metadata?.name ?? (player ? '母舰「曙光」' : ship.id),
    r: position.r,
    c: position.c,
    hp: ship.hull ?? metadata?.hull ?? 0,
    maxHp: ship.maxHull ?? metadata?.maxHull ?? 1,
    stab: ship.stability ?? metadata?.stability ?? 0,
    maxStab: ship.maxStability ?? metadata?.maxStability ?? 3,
    energy: {
      charge: resources.charge ?? 0,
      heat: resources.heat ?? 0,
    },
    mov: ship.movementAllowance ?? ship.movement ?? metadata?.movement ?? 0,
    vision: ship.vision ?? metadata?.vision ?? 0,
    mode: ship.mode ?? metadata?.form ?? 'ship',
    guarding: tacticalState.guarding === true,
    stunned: tacticalState.stunned === true,
    alerted: tacticalState.alerted === true,
    lastKnown,
    ghostTimer: 0,
    alive: ship.status === 'operational',
    intent: null,
  };
  if (player) {
    unit.loadout = resolveSkills(skills);
  } else {
    unit.skills = [...skills];
  }
  const telegraph = tacticalState.telegraph;
  if (telegraph) {
    unit.intent = {
      skill: { id: telegraph.skillId, name: telegraph.skillName },
      coveredTiles: (telegraph.coveredTiles ?? []).map(coordinate),
    };
  }
  return unit;
}

/**
 * Projects a team-scoped Application Read Model into the legacy HUD's
 * presentation shape. It does not read BattleSim or mutate the source state.
 */
export function projectLegacyPresentationState({
  scenario,
  readModel,
  ui = {},
  roundLength = 20,
} = {}) {
  if (!scenario?.units || !Array.isArray(scenario.units)) {
    throw new TypeError('Legacy presentation projection requires a Scenario DTO.');
  }
  const battle = readModel?.battle ?? readModel;
  if (!battle?.board?.cells || !Array.isArray(battle.ships)) {
    throw new TypeError('Legacy presentation projection requires a Battle Read Model.');
  }
  if (!Number.isInteger(roundLength) || roundLength <= 0) {
    throw new TypeError('roundLength must be a positive integer.');
  }

  const playerDefinition = scenario.units.find((unit) => unit.faction === 'player');
  if (!playerDefinition) throw new TypeError('Scenario DTO has no player unit.');
  const playerShip = battle.ships.find((ship) => ship.id === playerDefinition.id);
  if (!playerShip) throw new TypeError('Team Read Model does not contain the player ship.');

  const metadataById = new Map(scenario.units.map((unit) => [unit.id, unit]));
  const playerTeam = playerShip.team;
  const visibleEnemies = battle.ships.filter((ship) => ship.team !== playerTeam);
  const enemyViews = visibleEnemies.map((ship) => projectUnit(ship, metadataById.get(ship.id)));
  const visibleEnemyIds = new Set(enemyViews.map((enemy) => enemy.id));
  const ghosts = (battle.intel?.ghosts ?? [])
    .filter((ghost) => !visibleEnemyIds.has(ghost.id))
    .map((ghost) => {
      const position = coordinate(ghost.position);
      return {
        id: ghost.id,
        kind: 'ghost',
        name: '未知信号',
        r: position.r,
        c: position.c,
        hp: 0,
        maxHp: 1,
        stab: 0,
        maxStab: 3,
        energy: { charge: 0, heat: 0 },
        mov: 0,
        vision: 0,
        mode: 'ship',
        guarding: false,
        stunned: false,
        alerted: false,
        lastKnown: position,
        ghostTimer: ghost.ghostTurns,
        alive: true,
        ghostOnly: true,
        intent: null,
        skills: [],
      };
    });

  const map = battle.board.cells.map((row) => row.map((cell) => ({ type: cell.kind ?? 'unknown' })));
  map.spawns = {
    layout: scenario.provenance?.layout ?? null,
    metrics: scenario.provenance?.metrics ?? null,
    player: scenario.provenance?.playerSpawn ?? null,
    reactor: scenario.provenance?.reactor ?? null,
    stations: scenario.provenance?.stations ?? [],
    branchRooms: scenario.provenance?.branchRooms ?? [],
    enemies: scenario.provenance?.enemySpawns ?? [],
  };

  const player = projectUnit(playerShip, playerDefinition, { player: true });
  const intents = enemyViews
    .filter((enemy) => enemy.intent)
    .map((enemy) => ({
      enemy,
      tiles: enemy.intent.coveredTiles.map((tile) => ({ r: tile.r, c: tile.c })),
    }));
  const roundIndex = Number.isInteger(battle.roundIndex)
    ? battle.roundIndex
    : Math.floor((battle.btu ?? 0) / roundLength);
  const result = battle.result
    ? (battle.result.winner === playerTeam ? 'win' : 'lose')
    : null;

  return {
    turn: (scenario.turn ?? 0) + roundIndex,
    phase: result ? 'GAME_OVER' : (ui.phase ?? 'MOVE_PHASE'),
    mode: player.mode,
    hasMoved: playerShip.actionState?.hasMoved === true,
    hasActed: playerShip.actionState?.hasActed === true,
    hasModeSwitched: playerShip.actionState?.hasModeSwitched === true,
    map,
    player,
    enemies: [...enemyViews, ...ghosts],
    playerSkillIds: [...(playerShip.skillIds ?? playerDefinition.skillIds ?? [])],
    selectedSkill: ui.selectedSkill ?? null,
    aim: ui.aim ?? null,
    coveredTiles: ui.coveredTiles instanceof Map ? new Map(ui.coveredTiles) : new Map(),
    reachable: Array.isArray(ui.reachable) ? [...ui.reachable] : [],
    intents,
    visible: copyGrid(battle.intel?.visibleCells),
    explored: copyGrid(battle.intel?.exploredCells),
    stats: { ...(battle.stats ?? scenario.stats ?? {}) },
    objectives: (battle.objectives ?? []).map((objective) => ({ ...objective })),
    log: Array.isArray(ui.log) ? [...ui.log] : [],
    fx: Array.isArray(ui.fx) ? [...ui.fx] : [],
    result,
    skipPlayerTurn: false,
    loadoutOpen: ui.loadoutOpen === true,
    codexOpen: ui.codexOpen === true,
    mouseWorld: ui.mouseWorld ? { ...ui.mouseWorld } : { x: 0, y: 0 },
    hoverTile: ui.hoverTile ? { ...ui.hoverTile } : null,
    uiDirty: true,
  };
}
