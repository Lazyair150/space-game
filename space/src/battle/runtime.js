import { planLegacyPlayerSkill } from './player-skill-planning.js';
function deepFreeze(value) {
  if (Array.isArray(value)) { value.forEach(deepFreeze); return Object.freeze(value); }
  if (value && typeof value === 'object') { Object.values(value).forEach(deepFreeze); return Object.freeze(value); }
  return value;
}

import { planLegacyEnemyAttack } from './enemy-attack-planning.js';
import { legacyMovementAllowance, planLegacyEnemyMovement } from './enemy-planning.js';
/**
 * BattleRuntime is the single coordinator for one battle:
 * timeline, pulse/K, combat, action lifecycle, resources, ship assembly and
 * movement. It does not own the external V3 server; a synchronous port can be
 * attached when a caller has already obtained a tick decision.
 */
import {
  BattlePulseDriver,
  BattlePulseError,
  createPulseConfig,
} from './pulse.js';
import {
  BattleSim,
  createSimConfig,
  createSkill,
} from './battle-sim.js';
import { createShip, distance } from './combat.js';
import { createScheduledEvent } from './timeline.js';
import { BattleActionRegistry } from './action.js';
import { ResourceBook, createResourcePool } from './resources.js';
import { assembleShip } from './ship-assembly.js';
import { createGrid, createRoute, findGridPath, MovementPlan } from './movement.js';
import { replaceTerrainCells } from './terrain-domain.js';
import { MAX_RESOURCE } from '../config.js';

const DEFAULT_WEAPON = Object.freeze({ damage: 6, shieldDamage: 6, range: 3, projectileBTU: 1, guidanceMode: 'direct' });

function firstProvider(assembly, capability) {
  return assembly.capability(capability)?.providers?.[0]?.parameters ?? null;
}

function numberOr(value, fallback) {
  return Number.isFinite(value) ? value : fallback;
}

export function createAssembledShip({ assembly, team = 'A', id, position = { x: 0, y: 0 } } = {}) {
  if (!assembly) throw new Error('createAssembledShip 需要 assembly。');
  const hull = numberOr(firstProvider(assembly, 'hull')?.maxHp ?? firstProvider(assembly, 'hull')?.hp, 30);
  const shield = numberOr(firstProvider(assembly, 'shield')?.maxShield, 0);
  const energy = numberOr(firstProvider(assembly, 'energy')?.capacity, 3);
  const weaponParams = firstProvider(assembly, 'weapon');
  const weapon = weaponParams
    ? {
        id: `${assembly.blueprint.id}:weapon`,
        damage: numberOr(weaponParams.damage, DEFAULT_WEAPON.damage),
        shieldDamage: numberOr(weaponParams.shieldDamage, numberOr(weaponParams.damage, DEFAULT_WEAPON.shieldDamage)),
        range: numberOr(weaponParams.range, DEFAULT_WEAPON.range),
        projectileBTU: numberOr(weaponParams.projectileBTU, DEFAULT_WEAPON.projectileBTU),
        guidanceMode: weaponParams.guidanceMode ?? DEFAULT_WEAPON.guidanceMode,
        guidanceRange: numberOr(weaponParams.guidanceRange, numberOr(weaponParams.range, DEFAULT_WEAPON.range)),
      }
    : null;
  return {
    ship: createShip({
      id: id ?? `${assembly.blueprint.id}-1`,
      team,
      hull,
      shield,
      position,
      weapon,
    }),
    energyCapacity: energy,
    blueprintId: assembly.blueprint.id,
  };
}

function buildShips(ships, assembly) {
  if (Array.isArray(ships) && ships.length > 0) {
    return { ships, energyCapacities: new Map() };
  }
  const entries = Array.isArray(assembly) ? assembly : assembly ? [assembly] : [];
  if (entries.length < 2) {
    throw new Error('BattleRuntime 需要至少两艘飞船或两份 assembly。');
  }
  const built = entries.map((entry, index) => {
    const resolved = entry.assembly ?? assembleShip(entry);
    return createAssembledShip({
      assembly: resolved,
      team: entry.team ?? (index === 0 ? 'A' : 'B'),
      id: entry.id ?? `${resolved.blueprint.id}-${index + 1}`,
      position: entry.position ?? { x: index === 0 ? 1 : 6, y: 1 },
    });
  });
  return {
    ships: built.map((entry) => entry.ship),
    energyCapacities: new Map(built.map((entry) => [entry.ship.id, entry.energyCapacity])),
    assemblies: built.map((entry) => ({ id: entry.ship.id, blueprintId: entry.blueprintId })),
  };
}

function normalizeV3PortResult(result) {
  if (result && ['accepted', 'rejected', 'unknown'].includes(result.status)) {
    return {
      status: result.status,
      payload: result.payload === undefined ? null : structuredClone(result.payload),
    };
  }
  if (result?.state === 'accepted') {
    return { status: 'accepted', payload: structuredClone(result.body ?? result.payload ?? {}) };
  }
  if (result?.state === 'rejected') {
    return { status: 'rejected', payload: { reason: result.error ?? 'V3_REJECTED' } };
  }
  return { status: 'unknown', payload: { reason: result?.error ?? 'V3_RESULT_UNKNOWN' } };
}

export function createV3AdapterPort(adapter, {
  decisions = [],
  defaultDecision = null,
  isEligible = () => true,
} = {}) {
  if (!adapter || typeof adapter.submit !== 'function') {
    throw new Error('createV3AdapterPort 需要带 submit 的 adapter。');
  }
  if (typeof isEligible !== 'function') throw new Error('isEligible 必须是函数。');
  const resolved = new Map();
  for (const decision of decisions) {
    if (!decision?.requestId) throw new Error('decision 需要 requestId。');
    resolved.set(decision.requestId, normalizeV3PortResult(decision));
  }
  return {
    isEligible(shipId, runtime) {
      return isEligible(shipId, runtime) === true;
    },
    submit(request) {
      if (resolved.has(request.requestId)) {
        const decision = resolved.get(request.requestId);
        resolved.delete(request.requestId);
        return decision;
      }
      if (defaultDecision) return normalizeV3PortResult(defaultDecision);
      return { status: 'unknown', payload: { reason: 'awaiting-v3-decision', requestId: request.requestId } };
    },
    async resolve(request, runtime) {
      const result = normalizeV3PortResult(await adapter.submit(request, runtime));
      resolved.set(request.requestId, result);
      return result;
    },
    pending() {
      return resolved.size;
    },
  };
}

export class BattleRuntime {
  constructor({
    battleId = 'runtime',
    ships = null,
    assembly = null,
    roundLength = 20,
    pulseTimes = [1, 6, 11, 16],
    kMax = 1,
    skills = [],
    port = null,
    grid = null,
    terrainBoard = null,
    objectives = [],
    missionOutcomePolicy = null,
    missionRewards = [],
    missionOwnerTeam = 'A',
    scenarioMetadata = null,
    interceptionProviders = [],
  } = {}) {
    if (!['A', 'B'].includes(missionOwnerTeam)) {
      throw new TypeError('Mission owner team must be A or B.');
    }
    const built = buildShips(ships, assembly);
    this.sim = new BattleSim({
      battleId,
      ships: built.ships,
      config: createSimConfig({ roundLength }),
      visibilityAt: ({ ship, position }) => this._teamsSeeingPosition(position, ship.team),
      lineOfSightAt: ({ from, to }) => this.grid?.hasLineOfSight(from, to) ?? true,
      projectileBlockedAt: ({ position }) => !this.grid
        || !this.grid.isInside(position)
        || this.grid.isBlocked(position),
      interceptionProviders,
    });
    this.skills = new Map(skills.map((skill) => [skill.id, createSkill(skill)]));
    this.port = port;
    this._v3Inbox = new Map();
    this._resolvingV3Ticks = new Map();
    this.terrainBoard = terrainBoard;
    this.objectives = deepFreeze(structuredClone(objectives));
    this.missionOutcomePolicy = missionOutcomePolicy == null ? null : deepFreeze(structuredClone(missionOutcomePolicy));
    this.missionRewards = deepFreeze(structuredClone(missionRewards));
    this.missionOwnerTeam = missionOwnerTeam;
    this.scenarioMetadata = scenarioMetadata ? deepFreeze(structuredClone(scenarioMetadata)) : null;
    this.roundPhase = 'Planning';
    this.stats = {
      shots: 0, hits: 0, emptyShots: 0, damageDealt: 0, damageTaken: 0,
      kills: 0, guards: 0, overheat: 0,
      ...(scenarioMetadata?.stats ?? {}),
    };
    this.grid = grid ?? createGrid({
      id: `${battleId}:grid`,
      width: terrainBoard?.width ?? 8,
      height: terrainBoard?.height ?? 5,
      terrainBoard,
    });
    const occupiedAtStart = new Set();
    for (const ship of this.sim.ships) {
      if (!this.grid.isInside(ship.position) || this.grid.isBlocked(ship.position)) {
        throw new Error(`飞船 ${ship.id} 的初始位置无效或被地形阻挡。`);
      }
      const key = `${ship.position.x},${ship.position.y}`;
      if (occupiedAtStart.has(key)) throw new Error(`多艘飞船不能占据同一格：${key}`);
      occupiedAtStart.add(key);
    }
    this.energyCapacities = built.energyCapacities;
    this.resources = new ResourceBook(
      this.sim.ships.map((ship) =>
        createResourcePool({
          id: `energy:${ship.id}`,
          kind: 'capacity',
          capacity: this.energyCapacities.get(ship.id) ?? 3,
          unit: 'energy',
        }),
      ),
    );
    this.actions = new BattleActionRegistry();
    this._activeActions = new Map();
    this._movementPlans = new Map();
    this._roundActionState = new Map(this.sim.ships.map((ship) => [ship.id, {
      hasMoved: false,
      hasActed: false,
      hasModeSwitched: false,
    }]));
    this._scheduledPlayerSkillCosts = new Map();
    this._scheduledPlayerSkillSlots = new Set();
    this._pendingTelegraphEventIds = new Set();
    this._intelByTeam = new Map();
    this.roundLength = roundLength;
    this.pulse = new BattlePulseDriver(
      createPulseConfig({ roundLength, pulseTimes, kMax }),
      {
        ships: this.sim.ships,
        isEligible: (shipId) => this._isEligible(shipId),
        requestTick: (request) => (this.port ? this.port.submit(request, this) : 'rejected'),
      },
    );
    this._schedulePulses(0);
    this._refreshIntel();
  }

  get timeline() { return this.sim.timeline; }
  get trace() { return this.sim.trace; }
  get result() { return this.sim.result; }
  get btu() { return this.timeline.currentBTU; }
  getMissionOutcomePolicy() { return this.missionOutcomePolicy; }
  getMissionId() { return this.scenarioMetadata?.missionId ?? this.scenarioMetadata?.scenarioId ?? this.sim.battleId; }
  getMissionRewardDefinitions() { return this.missionRewards; }
  getMissionOwnerTeam() { return this.missionOwnerTeam; }

  _readyKey(shipId, skillId) { return `${shipId}:${skillId}`; }

  _isEligible(shipId) {
    const ship = this.sim.getShip(shipId);
    if (ship.status !== 'operational' || !this.port) return false;
    return typeof this.port.isEligible === 'function'
      && this.port.isEligible(shipId, this) === true;
  }

  _schedulePulses(roundIndex) {
    for (const time of this.pulse.config.pulseTimes) {
      const btu = roundIndex * this.roundLength + time;
      this.timeline.schedule(createScheduledEvent({
        id: `${this.sim.battleId}:pulse:${btu}`,
        btu,
        phase: 'Pulse',
        type: 'pulse.tick',
        stableKey: `pulse:${btu}`,
        payload: { btu, roundIndex },
      }));
    }
  }

  _scheduleRoundStart(roundIndex) {
    const btu = roundIndex * this.roundLength;
    this.timeline.schedule(createScheduledEvent({
      id: `${this.sim.battleId}:round-start:${roundIndex}`,
      btu,
      phase: 'RoundStart',
      type: 'round.start',
      stableKey: `round-start:${roundIndex}`,
      payload: { roundIndex },
    }));
    this._schedulePulses(roundIndex);
  }

  _applyRoundStartResources() {
    for (const ship of this.sim.ships) {
      if (ship.status !== 'operational' || !ship.resources) continue;
      const terrain = this.grid.terrainAt(ship.position);
      const changes = {};
      for (const key of ['charge', 'heat']) {
        const before = ship.resources[key] ?? 0;
        const delta = terrain?.resourceEffects?.[key] ?? 0;
        const after = Math.min(MAX_RESOURCE, Math.max(0, before + delta));
        ship.resources[key] = after;
        if (after !== before) changes[key] = { before, delta, after };
      }
      if (Object.keys(changes).length > 0) {
        this.sim._log('terrain.resource-regenerated', {
          shipId: ship.id,
          terrain: terrain?.kind ?? 'unknown',
          changes,
        });
      }
      if (ship.legacyKind === 'player' && (ship.resources.heat ?? 0) >= MAX_RESOURCE) {
        this.stats.overheat += 1;
        const applied = this.sim.applySystemDamage({
          targetId: ship.id,
          damage: 6,
          reason: 'overheat',
          btu: this.btu,
        });
        this.sim._log('legacy.overheat', {
          shipId: ship.id,
          heat: ship.resources.heat,
          damage: applied?.damage ?? 0,
          overheatCount: this.stats.overheat,
        });
      }
    }
  }

  _commitV3Inbox(request) {
    const committed = this.pulse.commitInbox(request.requestId, request.payload);
    const record = deepFreeze({
      requestId: committed.requestId,
      shipId: request.shipId,
      btu: request.btu,
      pulseId: request.pulseId,
      roundIndex: request.roundIndex,
      pulseIndex: request.pulseIndex,
      inboxSequence: committed.inboxSequence,
      payload: structuredClone(committed.result),
    });
    this._v3Inbox.set(record.requestId, record);
    this.sim._log('v3.tick.inbox-committed', {
      requestId: record.requestId,
      shipId: record.shipId,
      btu: record.btu,
      inboxSequence: record.inboxSequence,
      readyOrderCount: Array.isArray(record.payload?.readyOrders) ? record.payload.readyOrders.length : 0,
      worldVersion: record.payload?.worldVersion ?? null,
    });
    return record;
  }

  resolveUnknownTick(requestId) {
    const existing = this._resolvingV3Ticks.get(requestId);
    if (existing) return existing;
    const task = (async () => {
      if (!this.port || typeof this.port.resolve !== 'function') {
        throw new BattlePulseError('V3_RECONCILIATION_UNAVAILABLE', '当前没有可用的 V3 请求对账端口。');
      }
      const request = this.pulse.getRequest(requestId);
      if (!request || request.status !== 'unknown') {
        throw new BattlePulseError('UNKNOWN_REQUEST', `请求 ${requestId} 不存在或不是 Unknown 状态。`);
      }
      await this.port.resolve(request, this);
      const result = this.port.submit(request, this);
      if (!result || !['accepted', 'rejected', 'unknown'].includes(result.status)) {
        throw new BattlePulseError('INVALID_REQUEST_RESULT', 'V3 对账端口返回了无效状态。');
      }
      const resolved = this.pulse.resolveRequest(requestId, result.status, result.payload ?? null);
      if (resolved.status === 'accepted') this._commitV3Inbox(resolved);
      return resolved;
    })();
    this._resolvingV3Ticks.set(requestId, task);
    return task.finally(() => this._resolvingV3Ticks.delete(requestId));
  }

  _resolvePulse() {
    const pulse = this.pulse.runPulse();
    for (const request of pulse.requests) {
      if (request.status !== 'accepted') continue;
      this._commitV3Inbox(request);
    }
    if (pulse.pulseIndex === this.pulse.config.pulseTimes.length - 1) {
      this._scheduleRoundStart(pulse.roundIndex + 1);
    }
    return pulse;
  }

  scheduleWeapon({ attackerId, targetId, btu = null } = {}) {
    this._assertPlanningPhase();
    const attacker = this.sim.getShip(attackerId);
    const target = this.sim.getShip(targetId);
    const actionState = this._roundActionState.get(attackerId);
    if (attacker.status !== 'operational' || attacker.tacticalState?.stunned) {
      const error = new Error(`攻击舰不可用：${attackerId}`);
      error.code = 'ACTOR_UNAVAILABLE';
      throw error;
    }
    if (target.status !== 'operational') {
      const error = new Error(`目标不可用：${targetId}`);
      error.code = 'TARGET_UNAVAILABLE';
      throw error;
    }
    if (!attacker.weapon) {
      const error = new Error(`攻击舰没有可用武器：${attackerId}`);
      error.code = 'WEAPON_UNAVAILABLE';
      throw error;
    }
    if (actionState?.hasActed) {
      const error = new Error('本回合已经执行行动。');
      error.code = 'ROUND_ACTION_SPENT';
      throw error;
    }
    const scheduledBTU = this._resolvePostMovementBTU(attackerId, btu, '武器发射');
    const origin = this._plannedPosition(attackerId);
    const targetPosition = this._plannedPosition(targetId);
    if (distance(origin, targetPosition) > attacker.weapon.range) {
      const error = new Error('武器目标超出计划发射位置的射程。');
      error.code = 'WEAPON_OUT_OF_RANGE';
      throw error;
    }
    if (!this.grid.hasLineOfSight(origin, targetPosition)) {
      const error = new Error('武器射线被地形遮挡。');
      error.code = 'WEAPON_BLOCKED';
      throw error;
    }
    this.sim.scheduleWeapon({ attackerId, targetId, btu: scheduledBTU });
    if (actionState) actionState.hasActed = true;
    return Object.freeze({ attackerId, targetId, scheduledBTU });
  }

  lockEnemyTelegraphs({ playerId } = {}) {
    this._assertPlanningPhase();
    const player = this.sim.getShip(playerId);
    const enemies = this.sim.ships.filter((ship) => ship.team !== player.team && ship.status === 'operational'
      && !this._roundActionState.get(ship.id)?.hasActed
      && !ship.tacticalState?.stunned);
    const locked = [];
    for (const enemy of enemies) {
      const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === enemy.id);
      const projectedPosition = movement?.plan.route.waypoints.at(-1) ?? enemy.position;
      const attackOrigin = projectedPosition === enemy.position
        ? enemy : { ...enemy, position: { ...projectedPosition } };
      const rawPlan = planLegacyEnemyAttack({ enemy: attackOrigin, player, grid: this.grid });
      // A Telegraph is visible only when its locked post-movement attack origin is visible.
      // A currently visible enemy moving into fog must not reveal its hidden future position.
      const visibleToTeams = this._teamsSeeingPosition(projectedPosition, enemy.team);
      const plan = rawPlan ? deepFreeze({
        ...rawPlan,
        lockedOriginPosition: { ...projectedPosition },
        visibleToTeams,
      }) : null;
      const tacticalState = structuredClone(enemy.tacticalState ?? {});
      tacticalState.telegraph = plan;
      enemy.tacticalState = tacticalState;
      if (plan) {
        const actionState = this._roundActionState.get(enemy.id);
        if (actionState) actionState.hasActed = true;
        this.sim._log('enemy.telegraph.locked', {
          enemyId: enemy.id,
          enemyTeam: enemy.team,
          enemyPosition: { ...projectedPosition },
          visibleToTeams,
          skillId: plan.skillId,
          targetId: plan.targetId,
          lockedTargetPosition: { ...plan.lockedTargetPosition },
          coveredTiles: plan.coveredTiles.map((tile) => ({ ...tile })),
        });
        locked.push(plan);
      }
    }
    return Object.freeze(locked);
  }

  resolveEnemyTelegraphs() {
    if (!this.hasPendingRoundResolution()) {
      const error = new Error('必须先锁定本回合计划，才能排程敌方 Telegraph。');
      error.code = 'ROUND_NOT_LOCKED';
      throw error;
    }
    const pending = [];
    for (const enemy of this.sim.ships.filter((ship) => ship.status === 'operational')) {
      const plan = enemy.tacticalState?.telegraph;
      if (!plan) continue;
      enemy.tacticalState = { ...enemy.tacticalState, telegraph: null };
      const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === enemy.id);
      const finalMovementSegment = movement?.plan.segments.at(-1) ?? null;
      const impactBTU = finalMovementSegment?.endBTU ?? this.btu + 1;
      const eventId = this.sim._nextId('enemy-telegraph');
      this.timeline.schedule(createScheduledEvent({
        id: eventId,
        btu: impactBTU,
        phase: 'Impact',
        type: 'enemy.telegraph.impact',
        stableKey: eventId,
        payload: { plan },
      }));
      this._pendingTelegraphEventIds.add(eventId);
      pending.push(Object.freeze({ eventId, enemyId: enemy.id, skillId: plan.skillId, impactBTU }));
    }
    return Object.freeze(pending);
  }

  planEnemyMoves({ playerId, segmentBTU = 2 } = {}) {
    this._assertPlanningPhase();
    if (!Number.isInteger(segmentBTU) || segmentBTU <= 0) {
      const error = new Error('Enemy movement segmentBTU must be a positive integer.');
      error.code = 'INVALID_SEGMENT_BTU';
      throw error;
    }
    const player = this.sim.getShip(playerId);
    const operationalEnemies = this.sim.ships.filter((ship) => ship.team !== player.team && ship.status === 'operational');
    const busy = operationalEnemies.find((enemy) => [...this._movementPlans.values()].some((entry) => entry.shipId === enemy.id));
    if (busy) {
      const error = new Error(`Enemy already has an active movement plan: ${busy.id}`);
      error.code = 'MOVEMENT_ALREADY_SCHEDULED';
      throw error;
    }
    const enemies = operationalEnemies.filter((ship) => !this._roundActionState.get(ship.id)?.hasMoved
      && !this._roundActionState.get(ship.id)?.hasActed
      && !ship.tacticalState?.stunned);
    const planned = enemies.map((enemy) => ({
      enemy,
      result: planLegacyEnemyMovement({
        enemy,
        player,
        grid: this.grid,
        otherUnits: this.sim.ships,
      }),
    }));
    const output = [];
    for (const { enemy, result } of planned) {
      enemy.tacticalState = structuredClone(result.tacticalState);
      let movement = null;
      if (result.path.length > 1) {
        movement = this.scheduleMove({
          shipId: enemy.id,
          waypoints: result.path,
          segmentBTU,
        });
      }
      this.sim._log('enemy.plan', {
        enemyId: enemy.id,
        intent: result.intent,
        path: result.path,
      });
      output.push(Object.freeze({
        enemyId: enemy.id,
        intent: result.intent,
        path: result.path,
        movement,
      }));
    }
    return Object.freeze(output);
  }

  scheduleMeleeAttack({ playerId, btu = null } = {}) {
    this._assertPlanningPhase();
    const player = this.sim.getShip(playerId);
    const actionState = this._roundActionState.get(playerId);
    if (player.team !== 'A' || player.status !== 'operational' || player.mode !== 'mecha') {
      const error = new Error('激光刀仅可由机甲形态的己方飞船使用。');
      error.code = 'MELEE_MODE_UNAVAILABLE';
      throw error;
    }
    if (actionState?.hasActed) {
      const error = new Error('本回合已经执行行动。');
      error.code = 'ROUND_ACTION_SPENT';
      throw error;
    }
    const origin = this._plannedPosition(playerId);
    const target = this.sim.ships.find((ship) => ship.team !== player.team
      && ship.status === 'operational'
      && Math.max(
        Math.abs(origin.x - ship.position.x),
        Math.abs(origin.y - ship.position.y),
      ) <= 1);
    if (!target) {
      const error = new Error('没有相邻的可攻击敌方单位。');
      error.code = 'MELEE_NO_TARGET';
      throw error;
    }
    const scheduledBTU = this._resolvePostMovementBTU(playerId, btu, '近战');
    const damage = Math.max(1, Math.round(30 * (player.stability === 2 ? 0.7 : 1)));
    this.sim.scheduleLegacyMelee({
      shipId: playerId,
      targetId: target.id,
      damage,
      stabilityLoss: 1,
      lockedOriginPosition: { ...origin },
      btu: scheduledBTU,
    });
    if (actionState) actionState.hasActed = true;
    return Object.freeze({ shipId: playerId, targetId: target.id, damage, btu: scheduledBTU });
  }

  transformShip({ shipId, mode } = {}) {
    this._assertPlanningPhase();
    const ship = this.sim.getShip(shipId);
    const actionState = this._roundActionState.get(shipId);
    if (ship.team !== 'A' || ship.status !== 'operational') {
      const error = new Error('只有己方可用飞船能够切换形态。');
      error.code = 'TRANSFORM_UNAVAILABLE';
      throw error;
    }
    if (!['ship', 'mecha'].includes(mode)) {
      const error = new Error('未知飞船形态。');
      error.code = 'INVALID_SHIP_MODE';
      throw error;
    }
    if (ship.mode === mode) return Object.freeze({ shipId, mode, changed: false });
    if (actionState?.hasModeSwitched || actionState?.hasActed) {
      const error = new Error('本回合已切换形态或已行动。');
      error.code = 'ROUND_ACTION_SPENT';
      throw error;
    }
    ship.mode = mode;
    ship.movement = mode === 'mecha' ? 3 : 4;
    if (actionState) actionState.hasModeSwitched = true;
    this.sim._log('ship.transformed', { shipId, mode, movement: ship.movement });
    return Object.freeze({ shipId, mode, changed: true, movement: ship.movement });
  }

  guardShip({ shipId } = {}) {
    this._assertPlanningPhase();
    const ship = this.sim.getShip(shipId);
    const actionState = this._roundActionState.get(shipId);
    if (ship.team !== 'A' || ship.status !== 'operational' || actionState?.hasActed) {
      const error = new Error('当前飞船不能进入戒备。');
      error.code = 'ROUND_ACTION_SPENT';
      throw error;
    }
    ship.stability = Math.min(ship.maxStability ?? 3, (ship.stability ?? 0) + 1);
    ship.tacticalState = { ...(ship.tacticalState ?? {}), guarding: true };
    if (actionState) actionState.hasActed = true;
    this.sim._log('ship.guarding', { shipId, stability: ship.stability, damageReduction: 0.3 });
    return Object.freeze({ shipId, stability: ship.stability, guarding: true });
  }

  schedulePlayerSkill({ playerId, skillId, targetCell = null, btu = null } = {}) {
    this._assertPlanningPhase();
    const player = this.sim.getShip(playerId);
    const actionState = this._roundActionState.get(playerId);
    if (player.mode === 'mecha') {
      const error = new Error('机甲形态不能释放母舰技能。');
      error.code = 'SKILL_MODE_UNAVAILABLE';
      throw error;
    }
    if (player.status !== 'operational') {
      const error = new Error(`技能施放者不可用：${playerId}`);
      error.code = 'ACTOR_UNAVAILABLE';
      throw error;
    }
    const scheduledBTU = this._resolvePostMovementBTU(playerId, btu, '技能');
    const preview = this.previewPlayerSkill({ playerId, skillId, targetCell });
    if (!preview) {
      const error = new Error(`技能不可用或目标无效：${skillId}`);
      error.code = 'SKILL_UNAVAILABLE';
      throw error;
    }
    const origin = this._plannedPosition(playerId);
    const lockedOriginPosition = preview.dashLanding ?? origin;
    const plan = deepFreeze({ ...preview, lockedOriginPosition: { ...lockedOriginPosition } });
    if (plan.dashLanding && [...this._movementPlans.values()].some((entry) => entry.shipId === playerId)) {
      const error = new Error('Blink 不能与同一飞船的移动计划并行。');
      error.code = 'MOVEMENT_ALREADY_SCHEDULED';
      throw error;
    }
    const slotKey = `${playerId}:${scheduledBTU}`;
    if (this._scheduledPlayerSkillSlots.has(slotKey)) {
      const error = new Error('同一艘飞船在同一 BTU 只能提交一个玩家技能。');
      error.code = 'SKILL_SLOT_RESERVED';
      throw error;
    }
    if (actionState?.hasActed) {
      const error = new Error('本回合已执行行动。');
      error.code = 'ROUND_ACTION_SPENT';
      throw error;
    }
    const resourceKey = `${playerId}:${plan.element}`;
    const reserved = this._scheduledPlayerSkillCosts.get(resourceKey) ?? 0;
    const available = player.resources?.[plan.element] ?? 0;
    if (available - reserved < plan.cost) {
      const error = new Error('技能资源已被其他待结算技能预留。');
      error.code = 'SKILL_RESOURCE_RESERVED';
      throw error;
    }
    this.sim.scheduleLegacySkill({ shipId: playerId, plan, btu: scheduledBTU });
    this._scheduledPlayerSkillSlots.add(slotKey);
    this._scheduledPlayerSkillCosts.set(resourceKey, reserved + plan.cost);
    if (actionState) actionState.hasActed = true;
    if (plan.dashLanding && actionState) actionState.hasMoved = true;
    return Object.freeze({ playerId, skillId, scheduledBTU, targetCount: plan.targetEffects.length });
  }

  previewPlayerSkill({ playerId, skillId, targetCell = null } = {}) {
    const player = this.sim.getShip(playerId);
    const origin = this._plannedPosition(playerId);
    const planningPlayer = origin.x === player.position.x && origin.y === player.position.y
      ? player
      : { ...player, position: origin };
    const enemies = this.sim.ships.filter((ship) => ship.team !== player.team
      && Math.max(
        Math.abs(origin.x - ship.position.x),
        Math.abs(origin.y - ship.position.y),
      ) <= (planningPlayer.vision ?? 0)
      && this.grid.hasLineOfSight(origin, ship.position));
    return planLegacyPlayerSkill({
      player: planningPlayer, skillId, targetCell, enemies, grid: this.grid,
    });
  }

  _plannedPosition(shipId) {
    const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === shipId);
    return movement?.plan.route.waypoints.at(-1) ?? this.sim.getShip(shipId).position;
  }

  _resolvePostMovementBTU(shipId, requestedBTU, actionName) {
    const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === shipId);
    const finalSegmentBTU = movement?.plan.segments.at(-1)?.endBTU ?? null;
    const earliestBTU = Math.max(this.btu + 1, finalSegmentBTU ?? this.btu + 1);
    const scheduledBTU = requestedBTU ?? earliestBTU;
    if (!Number.isInteger(scheduledBTU) || scheduledBTU <= this.btu) {
      const error = new Error(`${actionName}结算时间必须晚于当前 BTU。`);
      error.code = 'INVALID_SCHEDULE_TIME';
      throw error;
    }
    if (scheduledBTU < earliestBTU) {
      const error = new Error(`${actionName}必须等待本回合移动计划完成后才能结算。`);
      error.code = 'ACTION_BEFORE_MOVEMENT';
      throw error;
    }
    return scheduledBTU;
  }

  hasPendingPlayerSkills() {
    return this._scheduledPlayerSkillSlots.size > 0;
  }

  hasPendingTelegraphs() {
    return this._pendingTelegraphEventIds.size > 0;
  }

  hasLockedEnemyTelegraphs() {
    return this.sim.ships.some((ship) => ship.tacticalState?.telegraph);
  }

  hasPendingMelee() {
    return this.timeline.snapshot().events.some((event) => event.type === 'legacy.player-melee.impact');
  }

  hasPendingMovement() {
    return this._movementPlans.size > 0;
  }

  previewMove({ shipId, destination, maxSteps = Infinity } = {}) {
    const ship = this.sim.getShip(shipId);
    const occupied = this.sim.ships
      .filter((other) => other.id !== shipId && other.status === 'operational')
      .map((other) => other.position);
    const path = findGridPath(this.grid, ship.position, destination, { occupied, maxSteps });
    return path ? Object.freeze(path.map((point) => Object.freeze({ ...point }))) : null;
  }

  scheduleMove({ shipId, destination, waypoints, segmentBTU = 2, blocked = () => false } = {}) {
    this._assertPlanningPhase();
    const ship = this.sim.getShip(shipId);
    if ([...this._movementPlans.values()].some((entry) => entry.shipId === shipId)) {
      const error = new Error(`飞船已有进行中的移动计划：${shipId}`);
      error.code = 'MOVEMENT_ALREADY_SCHEDULED';
      throw error;
    }
    const actionState = this._roundActionState.get(shipId);
    if (actionState?.hasMoved || actionState?.hasActed) {
      const error = new Error('本回合已移动或已行动，不能再次提交移动。');
      error.code = 'ROUND_ACTION_SPENT';
      throw error;
    }
    const route = createRoute({
      id: this.sim._nextId('move'),
      actorId: shipId,
      waypoints: waypoints ?? [ship.position, destination],
    });
    const origin = route.waypoints[0];
    if (origin.x !== ship.position.x || origin.y !== ship.position.y) {
      const error = new Error('移动路线起点必须与飞船当前权威位置一致。');
      error.code = 'INVALID_ROUTE_ORIGIN';
      throw error;
    }
    const movementAllowance = legacyMovementAllowance(ship);
    if (Number.isFinite(movementAllowance) && route.waypoints.length - 1 > movementAllowance) {
      const error = new Error(`移动路线超过当前行动力：${route.waypoints.length - 1}/${movementAllowance}。`);
      error.code = 'MOVEMENT_LIMIT_EXCEEDED';
      throw error;
    }
    const plan = new MovementPlan({
      route,
      grid: this.grid,
      segmentBTU,
      startBTU: this.btu,
    });
    const eventIds = [];
    this._movementPlans.set(route.id, { plan, shipId, blocked, eventIds });
    if (actionState) actionState.hasMoved = true;
    for (const [index, segment] of plan.segments.entries()) {
      const eventId = `${route.id}:segment:${index}`;
      eventIds.push(eventId);
      this.timeline.schedule(createScheduledEvent({
        id: eventId,
        btu: segment.endBTU,
        phase: 'Movement',
        type: 'movement.segment',
        stableKey: `move:${route.id}:${index}`,
        payload: { planId: route.id, segmentIndex: index, to: segment.to },
      }));
    }
    return plan.snapshot();
  }

  cancelMove({ shipId } = {}) {
    this._assertPlanningPhase();
    const entry = [...this._movementPlans.entries()].find(([, value]) => value.shipId === shipId);
    if (!entry) return false;
    const [planId, value] = entry;
    for (const eventId of value.eventIds) this.timeline.cancel(eventId);
    this._movementPlans.delete(planId);
    if (value.plan.committedSegments === 0) {
      const actionState = this._roundActionState.get(shipId);
      if (actionState) actionState.hasMoved = false;
    }
    this.sim._log('movement.cancelled', { planId, shipId, committedSegments: value.plan.committedSegments });
    return true;
  }

  _resolveMovement(batch) {
    const candidates = batch.events
      .map((event) => ({ event, entry: this._movementPlans.get(event.payload.planId) }))
      .filter((item) => item.entry);
    const dashCandidates = batch.events
      .filter((event) => event.type === 'legacy.player-skill.dash')
      .map((event) => ({ event, ship: this.sim.getShip(event.payload.shipId) }));

    // Movement plans and Blink share one same-BTU occupancy snapshot.
    const occupancy = new Map();
    for (const ship of this.sim.ships) {
      occupancy.set(`${ship.position.x},${ship.position.y}`, ship.id);
    }
    const destinations = new Map();
    const addDestination = (key) => destinations.set(key, (destinations.get(key) ?? 0) + 1);
    for (const item of candidates) addDestination(`${item.event.payload.to.x},${item.event.payload.to.y}`);
    for (const item of dashCandidates) addDestination(`${item.event.payload.landing.x},${item.event.payload.landing.y}`);
    const contested = new Set([...destinations.entries()]
      .filter(([, count]) => count > 1).map(([key]) => key));
    const committedMoves = [];

    for (const { event, entry } of candidates) {
      const ship = this.sim.getShip(entry.shipId);
      const targetKey = `${event.payload.to.x},${event.payload.to.y}`;
      const occupant = occupancy.get(targetKey);
      const occupied = (occupant !== undefined && occupant !== ship.id) || contested.has(targetKey);
      try {
        const from = { ...ship.position };
        const result = entry.plan.attemptNext({
          btu: batch.btu,
          blocked: entry.blocked(event.payload) || this.grid.isBlocked(event.payload.to),
          occupied,
        });
        ship.position = { ...result.position };
        if (from.x !== ship.position.x || from.y !== ship.position.y) {
          committedMoves.push({
            shipId: ship.id,
            team: ship.team,
            from,
            to: { ...ship.position },
            segment: result.committedSegments,
          });
        }
        if (result.state === 'completed' || result.state === 'blocked') {
          this._movementPlans.delete(event.payload.planId);
        }
      } catch (error) {
        this.sim._log('movement.error', { planId: event.payload.planId, message: error.message });
      }
    }

    for (const { event, ship } of dashCandidates) {
      const landing = event.payload.landing;
      const key = `${landing.x},${landing.y}`;
      const occupant = occupancy.get(key);
      if (ship.status !== 'operational' || !this.grid.isInside(landing)
        || this.grid.isBlocked(landing) || (occupant !== undefined && occupant !== ship.id)
        || contested.has(key)) {
        this.sim._log('ship.dash.blocked', { shipId: ship.id, landing, skillId: event.payload.skillId });
        continue;
      }
      const from = { ...ship.position };
      ship.position = { ...landing };
      committedMoves.push({
        shipId: ship.id,
        team: ship.team,
        from,
        to: { ...landing },
        segment: null,
        skillId: event.payload.skillId,
        dashed: true,
      });
    }

    // Resolve sight after every same-BTU movement has committed, so observers
    // are evaluated from one consistent post-movement position snapshot.
    for (const movement of committedMoves) {
      if (movement.dashed) {
        this.sim._log('ship.dashed', {
          shipId: movement.shipId, from: movement.from, to: movement.to, skillId: movement.skillId,
        });
      } else {
        this.sim._log('ship.moved', {
          shipId: movement.shipId, from: movement.from, to: movement.to, segment: movement.segment,
        });
      }
      const visibleFromTeams = this._teamsSeeingPosition(movement.from, movement.team);
      const visibleToTeams = this._teamsSeeingPosition(movement.to, movement.team);
      if (visibleFromTeams.length === 0 && visibleToTeams.length === 0) continue;
      this.sim._log('enemy.movement.observed', {
        enemyId: movement.shipId,
        visibleFromTeams,
        visibleToTeams,
        from: movement.from,
        to: movement.to,
        segment: movement.segment,
        dashed: movement.dashed === true,
      });
    }
  }

  _applyLegacySkillWorldEffects(batch) {
    for (const event of batch.events) {
      if (event.type !== 'legacy.player-skill.release') continue;
      const payload = event.payload;
      const actor = this.sim.getShip(payload.shipId);
      if (actor.status !== 'operational') continue;
      if (this.terrainBoard && payload.scorchTiles?.length) {
        this.terrainBoard = replaceTerrainCells(this.terrainBoard, payload.scorchTiles, 'scorched', {
          onlyKinds: ['deck', 'grate', 'coolant'],
        });
        this.grid = createGrid({
          id: this.grid.id,
          width: this.grid.width,
          height: this.grid.height,
          terrainBoard: this.terrainBoard,
        });
        this.sim._log('terrain.scorched', {
          sourceId: payload.shipId,
          skillId: payload.skillId,
          cells: payload.scorchTiles.filter((cell) => this.terrainBoard.cellAt(cell)?.kind === 'scorched'),
        });
      }

      const release = [...this.sim.trace].reverse().find((entry) => entry.kind === 'legacy.player-skill.released'
        && entry.btu === batch.btu && entry.shipId === payload.shipId && entry.skillId === payload.skillId);
      const missed = new Set(release?.missedTargets ?? []);
      for (const targetEffect of payload.targetEffects ?? []) {
        if (missed.has(targetEffect.targetId)) continue;
        const target = this.sim.ships.find((ship) => ship.id === targetEffect.targetId);
        if (!target || target.status !== 'operational' || target.team === actor.team) continue;
        target.tacticalState = {
          ...(target.tacticalState ?? {}),
          alerted: true,
          lastKnown: { ...actor.position },
        };
        this.sim._log('enemy.alerted', { enemyId: target.id, sourceId: actor.id, lastKnown: { ...actor.position } });
      }
      const knockbacks = (payload.targetEffects ?? []).filter((effect) => effect.knockback > 0 && !missed.has(effect.targetId));
      const planned = knockbacks.map((effect) => {
        const target = this.sim.ships.find((ship) => ship.id === effect.targetId);
        if (!target || target.status !== 'operational') return null;
        const dx = Math.sign(target.position.x - actor.position.x);
        const dy = Math.sign(target.position.y - actor.position.y);
        if (dx === 0 && dy === 0) return null;
        let position = { ...target.position };
        for (let step = 0; step < effect.knockback; step += 1) {
          const next = { x: position.x + dx, y: position.y + dy };
          const occupied = this.sim.ships.some((ship) => ship.id !== target.id
            && ship.status === 'operational'
            && ship.position.x === next.x && ship.position.y === next.y);
          if (!this.grid.isInside(next) || this.grid.isBlocked(next) || occupied) break;
          position = next;
        }
        return { target, from: { ...target.position }, to: position, skillId: payload.skillId };
      }).filter((entry) => entry && (entry.from.x !== entry.to.x || entry.from.y !== entry.to.y));
      const destinations = new Map();
      for (const entry of planned) {
        const key = `${entry.to.x},${entry.to.y}`;
        destinations.set(key, (destinations.get(key) ?? 0) + 1);
      }
      for (const entry of planned) {
        if (destinations.get(`${entry.to.x},${entry.to.y}`) > 1) continue;
        entry.target.position = { ...entry.to };
        this.sim._log('ship.knockback', {
          shipId: entry.target.id, from: entry.from, to: entry.to, skillId: entry.skillId,
        });
      }
    }
  }

  _applyLegacyMeleeWorldEffects(batch) {
    for (const event of batch.events) {
      if (event.type !== 'legacy.player-melee.impact') continue;
      const hit = [...this.sim.trace].reverse().find((entry) => entry.kind === 'legacy.player-melee.hit'
        && entry.btu === batch.btu && entry.shipId === event.payload.shipId
        && entry.targetId === event.payload.targetId);
      if (!hit) continue;
      const player = this.sim.getShip(event.payload.shipId);
      for (const enemy of this.sim.ships) {
        if (enemy.team === player.team || enemy.status !== 'operational') continue;
        const distance = Math.max(
          Math.abs(player.position.x - enemy.position.x),
          Math.abs(player.position.y - enemy.position.y),
        );
        if (distance > 9) continue;
        enemy.tacticalState = {
          ...(enemy.tacticalState ?? {}),
          alerted: true,
          lastKnown: { ...player.position },
        };
        this.sim._log('enemy.alerted', {
          enemyId: enemy.id,
          sourceId: player.id,
          reason: 'melee-alarm',
          lastKnown: { ...player.position },
        });
      }
    }
  }

  _assertPlanningPhase() {
    if (this.roundPhase !== 'Planning') {
      const error = new Error('本回合计划已经锁定，不能再提交或修改行动。');
      error.code = 'ROUND_NOT_PLANNING';
      throw error;
    }
  }

  commitRound() {
    if (this.roundPhase !== 'Planning') {
      const error = new Error('当前回合已经锁定或正在结算。');
      error.code = 'ROUND_NOT_PLANNING';
      throw error;
    }
    this.roundPhase = 'Locked';
    const roundIndex = this.pulse.roundIndex;
    const btu = this.btu;
    this.sim._log('round.plan-locked', { roundIndex, btu });
    return Object.freeze({ roundIndex, btu, roundPhase: this.roundPhase });
  }

  hasPendingRoundResolution() {
    return this.roundPhase === 'Locked' || this.roundPhase === 'Resolving';
  }

  step() {
    if (this.roundPhase === 'Locked') this.roundPhase = 'Resolving';
    if (this.pulse.unknownRequestIds.length > 0 || this.pulse.pendingRequestIds.length > 0) {
      const error = new Error('V3 Tick 请求尚未对账/提交 Inbox，战斗逻辑时间保持屏障。');
      error.code = 'PULSE_BARRIER';
      throw error;
    }
    const batch = this.sim.step();
    if (!batch) {
      if (this.sim.result) this.roundPhase = 'Terminal';
      return null;
    }
    if (batch.phase === 'Impact') {
      for (const event of batch.events) {
        if (event.type === 'enemy.telegraph.impact') this._pendingTelegraphEventIds.delete(event.id);
        if (event.type !== 'legacy.player-skill.release') continue;
        const { shipId, element, cost } = event.payload;
        this._scheduledPlayerSkillSlots.delete(`${shipId}:${batch.btu}`);
        const resourceKey = `${shipId}:${element}`;
        const remaining = Math.max(0, (this._scheduledPlayerSkillCosts.get(resourceKey) ?? 0) - cost);
        if (remaining === 0) this._scheduledPlayerSkillCosts.delete(resourceKey);
        else this._scheduledPlayerSkillCosts.set(resourceKey, remaining);
      }
    }
    if (batch.phase === 'Movement') this._resolveMovement(batch);
    if (batch.phase === 'Pulse') this._resolvePulse();
    if (batch.phase === 'Impact') {
      this._applyLegacySkillWorldEffects(batch);
      this._applyLegacyMeleeWorldEffects(batch);
    }
    if (batch.phase === 'RoundStart') {
      this.pulse.advanceRound();
      for (const actionState of this._roundActionState.values()) {
        actionState.hasMoved = false;
        actionState.hasActed = false;
        actionState.hasModeSwitched = false;
      }
      for (const ship of this.sim.ships) {
        const tacticalState = { ...(ship.tacticalState ?? {}), guarding: false };
        if (tacticalState.stunned) {
          tacticalState.stunned = false;
          ship.stability = 1;
          const actionState = this._roundActionState.get(ship.id);
          if (actionState) {
            actionState.hasMoved = true;
            actionState.hasActed = true;
          }
          this.sim._log('ship.stunned-turn-skipped', { shipId: ship.id, stability: ship.stability });
        }
        ship.tacticalState = tacticalState;
      }
      this._applyRoundStartResources();
      this._refreshIntel({ roundBoundary: true });
      if (!this.sim._terminal) this.roundPhase = 'Planning';
      this.sim._log('round.started', {
        roundIndex: this.pulse.roundIndex,
        btu: batch.btu,
        kRemaining: this.pulse.snapshot().kRemaining,
      });
    }
    if (batch.phase === 'Impact') this._settleActions(batch.btu);
    this._refreshIntel();
    return batch;
  }

  _settleActions(btu) {
    for (const [actionId, entry] of this._activeActions) {
      if (entry.resolveBTU > btu) continue;
      entry.action.completePhase();
      entry.action.complete();
      this.resources.commit(entry.reservationId);
      this._activeActions.delete(actionId);
    }
  }

  runUntilIdle(limit = 200) {
    let count = 0;
    while (!this.result && count < limit) {
      this.step();
      count += 1;
    }
    if (count >= limit && !this.result) throw new Error('BattleRuntime 未在限制内结束。');
    return this.result;
  }

  _teamsSeeingPosition(position, subjectTeam) {
    return ['A', 'B'].filter((team) => team !== subjectTeam
      && this.sim.ships.some((observer) => {
        if (observer.team !== team || observer.status !== 'operational') return false;
        const radius = Math.max(0, observer.vision ?? 0);
        const distance = Math.max(
          Math.abs(observer.position.x - position.x),
          Math.abs(observer.position.y - position.y),
        );
        return distance <= radius && this.grid.hasLineOfSight(observer.position, position);
      }));
  }

  _refreshIntel({ roundBoundary = false } = {}) {
    for (const team of ['A', 'B']) {
      const previous = this._intelByTeam.get(team);
      const visible = Array.from({ length: this.grid.height }, () => Array(this.grid.width).fill(false));
      const explored = previous?.explored
        ? previous.explored.map((row) => [...row])
        : Array.from({ length: this.grid.height }, () => Array(this.grid.width).fill(false));
      const rememberedTerrain = previous?.terrain
        ? previous.terrain.map((row) => row.map((cell) => cell ? { ...cell } : null))
        : Array.from({ length: this.grid.height }, () => Array(this.grid.width).fill(null));
      const contacts = new Map(previous?.contacts ?? []);
      const observers = this.sim.ships.filter((ship) => ship.team === team && ship.status === 'operational');
      for (const observer of observers) {
        const radius = Math.max(0, observer.vision ?? 0);
        for (let y = 0; y < this.grid.height; y += 1) {
          for (let x = 0; x < this.grid.width; x += 1) {
            const target = { x, y };
            const distance = Math.max(Math.abs(observer.position.x - x), Math.abs(observer.position.y - y));
            if (distance <= radius && this.grid.hasLineOfSight(observer.position, target)) visible[y][x] = true;
          }
        }
      }
      const enemies = this.sim.ships.filter((ship) => ship.team !== team);
      for (const enemy of enemies) {
        const isVisible = Boolean(visible[enemy.position.y]?.[enemy.position.x]);
        if (isVisible) {
          contacts.set(enemy.id, {
            id: enemy.id,
            position: { ...enemy.position },
            hull: enemy.hull,
            maxHull: enemy.maxHull,
            stability: enemy.stability,
            maxStability: enemy.maxStability,
            resources: enemy.resources ? { ...enemy.resources } : null,
            legacyKind: enemy.legacyKind,
            status: enemy.status,
            alerted: enemy.tacticalState?.alerted === true,
            ghostTurns: 3,
            lastSeenBTU: this.btu,
          });
        } else if (roundBoundary && contacts.has(enemy.id)) {
          const contact = contacts.get(enemy.id);
          const ghostTurns = contact.ghostTurns - 1;
          if (ghostTurns <= 0) contacts.delete(enemy.id);
          else contacts.set(enemy.id, { ...contact, ghostTurns });
        }
      }
      for (let y = 0; y < this.grid.height; y += 1) {
        for (let x = 0; x < this.grid.width; x += 1) {
          if (!visible[y][x]) continue;
          explored[y][x] = true;
          const terrain = this.grid.terrainAt({ x, y });
          rememberedTerrain[y][x] = {
            kind: terrain?.kind ?? (this.grid.isBlocked({ x, y }) ? 'blocked' : 'deck'),
            blocksMovement: this.grid.isBlocked({ x, y }),
            blocksLineOfSight: this.grid.blocksLineOfSight({ x, y }),
          };
        }
      }
      this._intelByTeam.set(team, { visible, explored, terrain: rememberedTerrain, contacts });
    }
  }

  snapshotForTeam(team) {
    if (!['A', 'B'].includes(team)) throw new TypeError('Viewer team must be A or B.');
    const full = this.snapshot();
    const intel = this._intelByTeam.get(team);
    const visibleEnemies = full.ships.filter((ship) => ship.team !== team
      && Boolean(intel?.visible[ship.position.y]?.[ship.position.x]));
    const visibleIds = new Set([
      ...full.ships.filter((ship) => ship.team === team).map((ship) => ship.id),
      ...visibleEnemies.map((ship) => ship.id),
    ]);
    const friendly = full.ships.filter((ship) => ship.team === team);
    const friendlyIds = new Set(friendly.map((ship) => ship.id));
    const projectedEnemies = visibleEnemies.map((ship) => ({
      id: ship.id,
      team: ship.team,
      hull: ship.hull,
      maxHull: ship.maxHull,
      shield: ship.shield,
      maxShield: ship.maxShield,
      position: ship.position,
      status: ship.status,
      mode: ship.mode,
      stability: ship.stability,
      maxStability: ship.maxStability,
      resources: ship.resources,
      legacyKind: ship.legacyKind,
      tacticalState: ship.tacticalState ? {
        alerted: ship.tacticalState.alerted === true,
        stunned: ship.tacticalState.stunned === true,
        guarding: ship.tacticalState.guarding === true,
        ...(ship.tacticalState.telegraph?.visibleToTeams?.includes(team) ? {
          telegraph: {
            skillId: ship.tacticalState.telegraph.skillId,
            skillName: ship.tacticalState.telegraph.skillName,
            damage: ship.tacticalState.telegraph.damage,
            coveredTiles: ship.tacticalState.telegraph.coveredTiles,
          },
        } : {}),
      } : null,
    }));
    const ghosts = [...(intel?.contacts ?? new Map()).values()]
      .filter((contact) => {
        const liveEnemy = full.ships.find((ship) => ship.id === contact.id);
        const currentlyVisible = liveEnemy
          && Boolean(intel?.visible[liveEnemy.position.y]?.[liveEnemy.position.x]);
        return !currentlyVisible && contact.ghostTurns > 0;
      })
      .map((contact) => ({
        id: contact.id,
        position: { ...contact.position },
        hull: contact.hull,
        maxHull: contact.maxHull,
        stability: contact.stability,
        maxStability: contact.maxStability,
        resources: contact.resources ? { ...contact.resources } : null,
        legacyKind: contact.legacyKind,
        status: contact.status,
        alerted: contact.alerted,
        ghostTurns: contact.ghostTurns,
        lastSeenBTU: contact.lastSeenBTU,
      }));
    const cells = full.board.cells.map((row, y) => row.map((cell, x) => {
      if (intel.visible[y][x]) return cell;
      if (intel.explored[y][x] && intel.terrain[y][x]) return intel.terrain[y][x];
      return { kind: 'unknown', blocksMovement: false, blocksLineOfSight: false };
    }));
    return deepFreeze({
      ...full,
      board: { ...full.board, cells },
      ships: [...friendly, ...projectedEnemies],
      projectiles: full.projectiles
        .filter((projectile) => projectile.visibleToTeams.includes(team) || friendlyIds.has(projectile.targetId))
        .map((projectile) => {
          const sourceVisible = projectile.visibleToTeams.includes(team);
          const targetVisible = projectile.targetVisibleToTeams.includes(team) || friendlyIds.has(projectile.targetId);
          return {
            id: projectile.id,
            position: projectile.position,
            launchBTU: projectile.launchBTU,
            impactBTU: projectile.impactBTU,
            flightProgressBTU: projectile.flightProgressBTU,
            flightDurationBTU: projectile.flightDurationBTU,
            incoming: friendlyIds.has(projectile.targetId),
            ...(sourceVisible ? {
              ownerId: projectile.ownerId,
              ...(projectile.originPosition ? { originPosition: projectile.originPosition } : {}),
            } : {}),
            ...(targetVisible ? { targetId: projectile.targetId } : {}),
            ...(targetVisible && projectile.targetPosition ? { targetPosition: projectile.targetPosition } : {}),
          };
        }),
      movement: full.movement.filter((entry) => visibleIds.has(entry.actorId)),
      actions: undefined,
      resources: undefined,
      intel: {
        visibleEnemyIds: visibleEnemies.map((ship) => ship.id),
        knownContacts: [...(intel?.contacts ?? new Map()).values()].map((contact) => ({
          id: contact.id, position: { ...contact.position }, ghostTurns: contact.ghostTurns,
          lastSeenBTU: contact.lastSeenBTU,
        })),
        visibleCells: intel.visible,
        exploredCells: intel.explored,
        ghosts,
      },
    });
  }

  snapshot() {
    return Object.freeze({
      battleId: this.sim.battleId,
      btu: this.btu,
      roundIndex: this.pulse.roundIndex,
      roundPhase: this.roundPhase,
      pendingEvents: this.timeline.pendingCount,
      board: Object.freeze({
        width: this.grid.width,
        height: this.grid.height,
        cells: Object.freeze(Array.from({ length: this.grid.height }, (_, y) => Object.freeze(
          Array.from({ length: this.grid.width }, (_, x) => {
            const terrain = this.grid.terrainAt({ x, y });
            return Object.freeze({
              kind: terrain?.kind ?? (this.grid.isBlocked({ x, y }) ? 'blocked' : 'deck'),
              blocksMovement: this.grid.isBlocked({ x, y }),
              blocksLineOfSight: this.grid.blocksLineOfSight({ x, y }),
            });
          }),
        ))),
      }),
      result: this.result,
      scenario: this.scenarioMetadata,
      stats: { ...this.stats },
      objectives: this.objectives.map((objective) => {
        const targetTeam = objective.faction === 'enemy' ? 'B'
          : objective.faction === 'player' ? 'A' : objective.faction;
        const destroyed = this.sim.ships.filter((ship) => ship.team === targetTeam && ship.status === 'destroyed').length;
        const requiredCount = objective.requiredCount ?? 1;
        return {
          ...objective,
          progress: Math.min(requiredCount, destroyed),
          remaining: Math.max(0, requiredCount - destroyed),
          state: destroyed >= requiredCount ? 'completed' : 'active',
        };
      }),
      portConnected: Boolean(this.port),
      v3: deepFreeze({
        configured: Boolean(this.port),
        pendingRequestIds: [...this.pulse.pendingRequestIds],
        unknownRequestIds: [...this.pulse.unknownRequestIds],
        inbox: [...this._v3Inbox.values()].map((entry) => ({
          requestId: entry.requestId,
          shipId: entry.shipId,
          btu: entry.btu,
          roundIndex: entry.roundIndex,
          inboxSequence: entry.inboxSequence,
          readyOrderCount: Array.isArray(entry.payload?.readyOrders) ? entry.payload.readyOrders.length : 0,
          worldVersion: entry.payload?.worldVersion ?? null,
        })),
      }),
      ships: this.sim.ships.map((ship) => Object.freeze({
        id: ship.id,
        team: ship.team,
        hull: ship.hull,
        maxHull: ship.maxHull,
        shield: ship.shield,
        maxShield: ship.maxShield,
        position: Object.freeze({ ...ship.position }),
        status: ship.status,
        weapon: ship.weapon,
        stability: ship.stability,
        maxStability: ship.maxStability,
        resources: ship.resources ? Object.freeze({ ...ship.resources }) : null,
        movement: ship.movement,
        movementAllowance: legacyMovementAllowance(ship),
        vision: ship.vision,
        legacyKind: ship.legacyKind,
        mode: ship.mode,
        skillIds: ship.skillIds,
        tacticalState: ship.tacticalState ? deepFreeze(structuredClone(ship.tacticalState)) : null,
        actionState: deepFreeze({ ...(this._roundActionState.get(ship.id) ?? {}) }),
      })),
      projectiles: Object.freeze([...this.sim.projectiles.values()].map((projectile) => deepFreeze({
        id: projectile.id,
        ownerId: projectile.ownerId,
        targetId: projectile.targetId,
        position: projectile.position ? { ...projectile.position } : null,
        originPosition: projectile.originPosition ? { ...projectile.originPosition } : null,
        targetPosition: projectile.targetPosition ? { ...projectile.targetPosition } : null,
        launchBTU: projectile.launchBTU,
        impactBTU: projectile.impactBTU,
        flightProgressBTU: projectile.flightProgressBTU,
        flightDurationBTU: projectile.flightDurationBTU,
        guidanceMode: projectile.guidanceMode,
        guidanceState: projectile.guidanceState,
        visibleToTeams: [...(projectile.visibleToTeams ?? [])],
        targetVisibleToTeams: [...(projectile.targetVisibleToTeams ?? [])],
      }))),
      movement: Object.freeze([...this._movementPlans.values()].map((entry) => entry.plan.snapshot())),
      actions: this.actions.snapshot(),
      resources: this.resources.snapshot(),
    });
  }
}
