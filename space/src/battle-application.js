import { createLegacyRuntimeOptions } from './battle/legacy-runtime-adapter.js';
import { BattleRuntime } from './battle/runtime.js';
import { projectObjectiveFacts, projectObjectives } from './battle/objectives.js';
import { evaluateMissionOutcome } from './battle/mission-outcome.js';
import { projectMissionRewards } from './battle/mission-rewards.js';

const COMMAND = Object.freeze({
  MOVE_SHIP: 'MoveShip',
  CANCEL_MOVE: 'CancelMove',
  PLAN_ENEMY_MOVES: 'PlanEnemyMoves',
  LOCK_ENEMY_TELEGRAPHS: 'LockEnemyTelegraphs',
  RESOLVE_ENEMY_TELEGRAPHS: 'ResolveEnemyTelegraphs',
  LAUNCH_WEAPON: 'LaunchWeapon',
  RELEASE_PLAYER_SKILL: 'ReleasePlayerSkill',
  TRANSFORM_SHIP: 'TransformShip',
  GUARD_SHIP: 'GuardShip',
  MELEE_ATTACK: 'MeleeAttack',
  COMMIT_ROUND: 'CommitRound',
  ADVANCE: 'AdvanceBattle',
});

function accepted(data = {}) {
  return Object.freeze({ status: 'accepted', data: Object.freeze(data) });
}
function rejected(code, message) {
  return Object.freeze({ status: 'rejected', code, message });
}

function cloneAndFreeze(value) {
  if (Array.isArray(value)) return Object.freeze(value.map(cloneAndFreeze));
  if (value && typeof value === 'object') {
    const copy = {};
    for (const [key, entry] of Object.entries(value)) copy[key] = cloneAndFreeze(entry);
    return Object.freeze(copy);
  }
  return value;
}

function stableValue(value) {
  if (Array.isArray(value)) return value.map(stableValue);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.keys(value).sort().map((key) => [key, stableValue(value[key])]));
  }
  return value;
}

function commandFingerprint(command) {
  return JSON.stringify(stableValue(command));
}

const TEAM_LOG_KINDS = new Set([
  'ship.transformed', 'ship.guarding', 'ship.moved', 'movement.cancelled', 'ship.dashed',
  'ship.dash.blocked', 'legacy.player-skill.released', 'legacy.player-skill.cancelled',
  'skill.released', 'weapon.cancelled', 'weapon.outOfRange', 'projectile.launched', 'projectile.missed', 'projectile.blocked', 'projectile.struck-ship', 'projectile.intercepted', 'interception.unavailable', 'projectile.lock-lost',
  'ship.stunned-turn-skipped', 'legacy.overheat', 'terrain.resource-regenerated',
]);

function projectCombatLog(trace, battle, team, roster = battle.ships) {
  const friendlyIds = new Set(battle.ships.filter((ship) => ship.team === team).map((ship) => ship.id));
  const hostileIds = new Set(roster.filter((ship) => ship.team !== team).map((ship) => ship.id));
  const entries = [];
  const append = (kind, event, fields = {}) => entries.push({ kind, btu: event.btu, ...fields });
  for (const event of trace) {
    if (event.kind === 'projectile.launched' && !friendlyIds.has(event.ownerId)) {
      if ((event.visibleToTeams ?? []).includes(team)) append('enemy.weapon.launched', event, {
        enemyId: event.ownerId,
        position: event.ownerPosition,
        ...((event.targetVisibleToTeams ?? []).includes(team) ? { targetId: event.targetId } : {}),
        impactBTU: event.impactBTU,
      });
      continue;
    }
    if (event.kind === 'enemy.movement.observed') {
      const sawOrigin = (event.visibleFromTeams ?? []).includes(team);
      const sawDestination = (event.visibleToTeams ?? []).includes(team);
      if (sawOrigin && sawDestination) append('enemy.moved.spotted', event, {
        enemyId: event.enemyId, from: event.from, to: event.to, dashed: event.dashed === true,
      });
      else if (sawOrigin) append('enemy.moved.lost', event, {
        enemyId: event.enemyId, lastVisiblePosition: event.from,
      });
      else if (sawDestination) append('enemy.entered.vision', event, {
        enemyId: event.enemyId, position: event.to,
      });
      continue;
    }
    if (event.kind === 'enemy.telegraph.locked') {
      if ((event.visibleToTeams ?? []).includes(team)) append('enemy.telegraph.spotted', event, {
        enemyId: event.enemyId,
        enemyPosition: event.enemyPosition,
        skillId: event.skillId,
        targetId: event.targetId,
        lockedTargetPosition: event.lockedTargetPosition,
        coveredTiles: event.coveredTiles,
      });
      continue;
    }
    if (event.kind === 'round.plan-locked' || event.kind === 'round.started') {
      append(event.kind, event, { roundIndex: event.roundIndex });
      continue;
    }
    if (event.kind === 'damage.applied') {
      if (friendlyIds.has(event.targetId)) {
        const visibleSources = (event.sourceVisibility ?? [])
          .filter((source) => (source.visibleToTeams ?? []).includes(team))
          .map((source) => ({ id: source.sourceId, position: source.position }));
        append('damage.received', event, {
          targetId: event.targetId,
          damage: event.damage,
          shieldDamage: event.shieldDamage ?? 0,
          guarded: event.guardUsed === true,
          ...(visibleSources.length > 0 ? { visibleSources } : {}),
        });
      }
      else {
        const sourceIds = (event.sourceIds ?? (event.sourceId ? [event.sourceId] : []))
          .filter((id) => friendlyIds.has(id));
        const visibleImpact = event.targetVisibility?.visibleToTeams?.includes(team)
          ? { position: event.targetVisibility.position }
          : {};
        if (sourceIds.length === 1) append('damage.dealt', event, {
          sourceId: sourceIds[0], damage: event.damage, shieldDamage: event.shieldDamage ?? 0,
          ...visibleImpact,
        });
        else if (sourceIds.length > 1) append('damage.dealt', event, {
          sourceIds, damage: event.damage, shieldDamage: event.shieldDamage ?? 0,
          ...visibleImpact,
        });
      }
      continue;
    }
    if (event.kind === 'system.damage.applied') {
      if (friendlyIds.has(event.targetId)) append('damage.received', event, {
        targetId: event.targetId, damage: event.damage, reason: event.reason,
      });
      continue;
    }
    if (event.kind === 'ship.destroyed') {
      const ids = (event.ids ?? []).filter((id) => friendlyIds.has(id));
      const hostileCount = (event.ids ?? []).filter((id) => hostileIds.has(id)).length;
      if (ids.length) append('ship.destroyed', event, { ids });
      // Mission progress is safe to disclose as an aggregate; hostile identities are never copied.
      if (hostileCount > 0) append('enemy.destroyed', event, { count: hostileCount });
      continue;
    }
    if (!TEAM_LOG_KINDS.has(event.kind)) continue;
    const actorId = event.shipId ?? event.attackerId ?? event.ownerId;
    if (!friendlyIds.has(actorId)) continue;
    switch (event.kind) {
      case 'ship.transformed': append(event.kind, event, { shipId: actorId, mode: event.mode }); break;
      case 'ship.guarding': append(event.kind, event, { shipId: actorId, stability: event.stability }); break;
      case 'ship.moved': append(event.kind, event, { shipId: actorId, from: event.from, to: event.to, segment: event.segment }); break;
      case 'movement.cancelled': append(event.kind, event, { shipId: actorId, committedSegments: event.committedSegments }); break;
      case 'ship.dashed': append(event.kind, event, { shipId: actorId, from: event.from, to: event.to }); break;
      case 'ship.dash.blocked': append(event.kind, event, { shipId: actorId, skillId: event.skillId }); break;
      case 'legacy.player-skill.released': append('skill.released', event, { shipId: actorId, skillId: event.skillId, resourceAfter: event.resourceAfter }); break;
      case 'legacy.player-skill.cancelled': append('skill.cancelled', event, { shipId: actorId, skillId: event.skillId, reason: event.reason }); break;
      case 'skill.released': append(event.kind, event, { shipId: actorId, skillId: event.skillId }); break;
      case 'weapon.cancelled':
      case 'weapon.outOfRange': append(event.kind, event, { shipId: actorId }); break;
      case 'projectile.launched': append('weapon.launched', event, { shipId: actorId, impactBTU: event.impactBTU }); break;
      case 'projectile.missed': append(event.kind, event, { shipId: actorId, reason: event.reason }); break;
      case 'projectile.lock-lost': append(event.kind, event, { shipId: actorId, reason: event.reason }); break;
      case 'projectile.blocked': append(event.kind, event, {
        shipId: actorId,
        blockedAt: event.blockedAt,
      }); break;
      case 'projectile.struck-ship': append(event.kind, event, {
        shipId: actorId,
        position: event.position,
      }); break;
      case 'projectile.intercepted': append(event.kind, event, {
        shipId: actorId,
        chargesRemaining: event.chargesRemaining,
        responseBTU: event.responseBTU,
      }); break;
      case 'interception.unavailable': append(event.kind, event, {
        shipId: actorId,
        reason: event.reason,
      }); break;
      case 'ship.stunned-turn-skipped': append(event.kind, event, { shipId: actorId }); break;
      case 'legacy.overheat': append(event.kind, event, { shipId: actorId, damage: event.damage }); break;
      case 'terrain.resource-regenerated': {
        const changes = {};
        for (const key of ['charge', 'heat']) {
          const change = event.changes?.[key];
          if (change) changes[key] = {
            before: change.before,
            delta: change.delta,
            after: change.after,
          };
        }
        append('resource.regenerated', event, { shipId: actorId, changes });
        break;
      }
      default: break;
    }
  }
  return cloneAndFreeze(entries.slice(-100));
}

/**
 * One application boundary for one battle session.
 * UI sends commands and consumes immutable read models; it never receives
 * Runtime, BattleSim, or mutable domain objects.
 */
export class BattleApplication {
  #runtime;
  #closed = false;
  #revision = 0;
  #listeners = new Set();
  #commands = new Map();
  #notifying = false;

  constructor(options = {}) {
    this.#runtime = new BattleRuntime(options);
    this.sessionId = options.battleId ?? 'runtime';
  }

  dispatch(command) {
    if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
    if (this.#notifying) return rejected('REENTRANT_COMMAND', 'A command cannot be dispatched from a state notification.');
    if (!command || typeof command.type !== 'string' || command.type.trim() === '') {
      return rejected('INVALID_COMMAND', 'A command type is required.');
    }

    if (command.commandId) {
      const fingerprint = commandFingerprint(command);
      const previous = this.#commands.get(command.commandId);
      if (previous) {
        return previous.fingerprint === fingerprint
          ? previous.result
          : rejected('COMMAND_ID_REUSED', 'This CommandId was already used with a different payload.');
      }
    }

    if (command.expectedRevision !== undefined && command.expectedRevision !== this.#revision) {
      return rejected('STALE_REVISION', `Expected revision ${command.expectedRevision}, current revision is ${this.#revision}.`);
    }

    let result;
    try {
      switch (command.type) {
        case COMMAND.MOVE_SHIP: {
          const plan = this.#runtime.scheduleMove({
            shipId: command.shipId,
            destination: command.destination,
            waypoints: command.waypoints,
            segmentBTU: command.segmentBTU,
          });
          result = accepted({ plan });
          break;
        }
        case COMMAND.RESOLVE_ENEMY_TELEGRAPHS: {
          if (!this.#runtime.hasPendingRoundResolution()) this.#runtime.commitRound();
          this.#runtime.resolveEnemyTelegraphs();
          result = accepted({ scheduled: true });
          break;
        }
        case COMMAND.LOCK_ENEMY_TELEGRAPHS: {
          this.#runtime.lockEnemyTelegraphs({ playerId: command.playerId });
          result = accepted({ locked: true });
          break;
        }
        case COMMAND.PLAN_ENEMY_MOVES: {
          this.#runtime.planEnemyMoves({
            playerId: command.playerId,
            segmentBTU: command.segmentBTU,
          });
          result = accepted();
          break;
        }
        case COMMAND.CANCEL_MOVE: {
          const cancelled = this.#runtime.cancelMove({ shipId: command.shipId });
          result = cancelled ? accepted({ shipId: command.shipId })
            : rejected('NO_ACTIVE_MOVE', `No active movement plan for ${command.shipId}.`);
          break;
        }
        case COMMAND.MELEE_ATTACK: {
          result = accepted(this.#runtime.scheduleMeleeAttack({
            playerId: command.playerId,
            btu: command.btu,
          }));
          break;
        }
        case COMMAND.TRANSFORM_SHIP: {
          result = accepted(this.#runtime.transformShip({ shipId: command.shipId, mode: command.mode }));
          break;
        }
        case COMMAND.GUARD_SHIP: {
          result = accepted(this.#runtime.guardShip({ shipId: command.shipId }));
          break;
        }
        case COMMAND.RELEASE_PLAYER_SKILL: {
          const scheduled = this.#runtime.schedulePlayerSkill({
            playerId: command.playerId,
            skillId: command.skillId,
            targetCell: command.targetCell ?? null,
            btu: command.btu,
          });
          result = accepted(scheduled);
          break;
        }
        case COMMAND.LAUNCH_WEAPON: {
          const scheduled = this.#runtime.scheduleWeapon({
            attackerId: command.attackerId,
            targetId: command.targetId,
            btu: command.btu ?? null,
          });
          result = accepted(scheduled);
          break;
        }
        case COMMAND.COMMIT_ROUND: {
          const round = this.#runtime.commitRound();
          result = accepted({ roundIndex: round.roundIndex, roundPhase: round.roundPhase });
          break;
        }
        case COMMAND.ADVANCE: {
          if (!this.#runtime.hasPendingRoundResolution()) this.#runtime.commitRound();
          const batch = this.#runtime.step();
          result = batch ? accepted({ batch }) : rejected('NO_PENDING_EVENT', 'There is no pending battle event.');
          break;
        }
        default:
          result = rejected('UNKNOWN_COMMAND', `Unsupported command: ${command.type}`);
      }
    } catch (error) {
      result = rejected(error.code ?? 'COMMAND_FAILED', error.message);
    }

    if (command.commandId) {
      this.#commands.set(command.commandId, {
        fingerprint: commandFingerprint(command),
        result,
      });
    }
    if (result.status === 'accepted') {
      this.#revision += 1;
      this.#publish();
    }
    return result;
  }

  previewPlayerSkill({ playerId, skillId, targetCell = null } = {}) {
    if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
    try {
      const plan = this.#runtime.previewPlayerSkill({ playerId, skillId, targetCell });
      return plan
        ? Object.freeze({ status: 'available', plan })
        : Object.freeze({ status: 'unavailable', plan: null });
    } catch (error) {
      return rejected(error.code ?? 'SKILL_PREVIEW_FAILED', error.message);
    }
  }

  previewMove({ shipId, destination, maxSteps = Infinity } = {}) {
    if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
    try {
      const path = this.#runtime.previewMove({ shipId, destination, maxSteps });
      return path
        ? Object.freeze({ status: 'available', path })
        : Object.freeze({ status: 'unreachable', path: null });
    } catch (error) {
      return rejected(error.code ?? 'PREVIEW_FAILED', error.message);
    }
  }

  hasUnknownV3Requests() {
    return !this.#closed && this.#runtime.pulse.unknownRequestIds.length > 0;
  }

  async resolveUnknownV3Request(requestId) {
    if (this.#closed) throw new Error('BattleApplication is closed.');
    return this.#runtime.resolveUnknownTick(requestId);
  }

  hasPendingRoundResolution() {
    return !this.#closed && this.#runtime.hasPendingRoundResolution();
  }

  hasPendingPlayerSkills() {
    return !this.#closed && this.#runtime.hasPendingPlayerSkills();
  }

  hasPendingTelegraphs() {
    return !this.#closed && this.#runtime.hasPendingTelegraphs();
  }

  hasLockedEnemyTelegraphs() {
    return !this.#closed && this.#runtime.hasLockedEnemyTelegraphs();
  }

  hasPendingMelee() {
    return !this.#closed && this.#runtime.hasPendingMelee();
  }

  hasPendingMovement() {
    return !this.#closed && this.#runtime.hasPendingMovement();
  }

  readForTeam(team) {
    if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
    const teamBattle = this.#runtime.snapshotForTeam(team);
    const roster = this.#runtime.snapshot().ships.map(({ id, team: shipTeam }) => ({ id, team: shipTeam }));
    const combatLog = projectCombatLog(this.#runtime.trace, teamBattle, team, roster);
    const objectives = projectObjectives(
      teamBattle.objectives ?? [],
      projectObjectiveFacts(this.#runtime.trace, roster, team),
    );
    const battle = Object.freeze({ ...teamBattle, objectives });
    const isMissionOwner = team === this.#runtime.getMissionOwnerTeam();
    const missionOutcome = isMissionOwner
      ? evaluateMissionOutcome(this.#runtime.getMissionOutcomePolicy(), objectives)
      : Object.freeze({
        state: 'unsupported',
        reason: 'not-mission-owner',
        objectiveIds: Object.freeze([]),
      });
    const missionRewards = isMissionOwner
      ? projectMissionRewards(
        this.#runtime.getMissionId(),
        missionOutcome,
        this.#runtime.getMissionRewardDefinitions(),
      )
      : Object.freeze({
        state: 'unsupported',
        reason: 'not-mission-owner',
        claims: Object.freeze([]),
      });
    return Object.freeze({
      revision: this.#revision,
      battle,
      combatLog,
      objectives,
      missionOutcome,
      missionRewards,
    });
  }

  read() {
    return cloneAndFreeze({
      sessionId: this.sessionId,
      revision: this.#revision,
      closed: this.#closed,
      battle: this.#runtime.snapshot(),
      events: this.#runtime.trace,
    });
  }

  subscribe(listener) {
    if (this.#closed) throw new Error('Battle session is closed.');
    if (typeof listener !== 'function') throw new TypeError('listener 必须是函数。');
    this.#listeners.add(listener);
    return () => this.#listeners.delete(listener);
  }

  #publish() {
    const view = this.read();
    this.#notifying = true;
    try {
      for (const listener of [...this.#listeners]) {
        try { listener(view); } catch { /* presentation observers cannot roll back domain commits */ }
      }
    } finally {
      this.#notifying = false;
    }
  }

  close() {
    if (this.#closed) return false;
    this.#closed = true;
    this.#runtime.pulse.close();
    this.#listeners.clear();
    return true;
  }

  get closed() { return this.#closed; }
}

export function createBattleApplication(options) {
  return new BattleApplication(options);
}

export { COMMAND as BATTLE_COMMAND };


/** Application-layer composition for a migrated legacy scenario. */
export function createLegacyBattleApplication(scenario, runtimeConfig = {}) {
  return createBattleApplication(createLegacyRuntimeOptions(scenario, runtimeConfig));
}
