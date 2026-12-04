/**
 * Headless vertical slice: ship → weapon → projectile → simultaneous impact →
 * optional skill release → terminal check.
 *
 * This is deliberately small and deterministic; it is not the final game loop.
 * Every timing value is explicit. No Date.now(), setTimeout or frame rate.
 */

import { BattleTimeline, createBattleConfig, createScheduledEvent } from './timeline.js';
import {
  COMBAT_REASON,
  CombatError,
  checkTerminal,
  createEffect,
  createProjectile,
  advanceProjectile,
  createShip,
  distance,
  inWeaponRange,
  resolveEffectBatch,
} from './combat.js';

export const SIM_PHASES = Object.freeze(['Pulse', 'Movement', 'Launch', 'Impact', 'RoundStart', 'Terminal']);

export function createSimConfig({ roundLength = 20 } = {}) {
  return createBattleConfig({ roundLength, causalPhases: SIM_PHASES });
}

export function createSkill(input) {
  const id = input?.id;
  if (typeof id !== 'string' || id.trim() === '') {
    throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'skill.id 必须是非空字符串。');
  }
  if (!Number.isFinite(input.damage) || input.damage < 0) {
    throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'skill.damage 必须是非负数字。');
  }
  if (!Number.isFinite(input.range) || input.range < 0) {
    throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'skill.range 必须是非负数字。');
  }
  return Object.freeze({
    id,
    name: input.name ?? id,
    damage: input.damage,
    shieldDamage: input.shieldDamage ?? input.damage,
    range: input.range,
    tags: Object.freeze([...(input.tags ?? [])]),
  });
}

function projectilePathCells(from, to) {
  let x = Math.round(from.x), y = Math.round(from.y);
  const endX = Math.round(to.x), endY = Math.round(to.y);
  const dx = Math.abs(endX - x), dy = Math.abs(endY - y);
  const sx = x < endX ? 1 : -1;
  const sy = y < endY ? 1 : -1;
  let ix = 0, iy = 0;
  const cells = [];
  const add = (cell) => {
    if (!cells.some((entry) => entry.x === cell.x && entry.y === cell.y)) cells.push(cell);
  };
  while (ix < dx || iy < dy) {
    const xCross = (1 + 2 * ix) * dy;
    const yCross = (1 + 2 * iy) * dx;
    if (xCross === yCross) {
      if (ix < dx) add({ x: x + sx, y });
      if (iy < dy) add({ x, y: y + sy });
      if (ix < dx) { x += sx; ix += 1; }
      if (iy < dy) { y += sy; iy += 1; }
      add({ x, y });
    } else if (xCross < yCross) {
      x += sx;
      ix += 1;
      add({ x, y });
    } else {
      y += sy;
      iy += 1;
      add({ x, y });
    }
  }
  return cells;
}

export class BattleSim {
  constructor({ battleId = 'sim', ships, config = createSimConfig(), visibilityAt = null, lineOfSightAt = null, projectileBlockedAt = null }) {
    if (!Array.isArray(ships) || ships.length < 2) {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, '至少需要两艘飞船。');
    }
    this.battleId = battleId;
    this.config = config;
    if (visibilityAt !== null && typeof visibilityAt !== 'function') {
      throw new TypeError('visibilityAt 必须是函数或 null。');
    }
    this.visibilityAt = visibilityAt;
    if (lineOfSightAt !== null && typeof lineOfSightAt !== 'function') {
      throw new TypeError('lineOfSightAt 必须是函数或 null。');
    }
    this.lineOfSightAt = lineOfSightAt;
    if (projectileBlockedAt !== null && typeof projectileBlockedAt !== 'function') {
      throw new TypeError('projectileBlockedAt 必须是函数或 null。');
    }
    this.projectileBlockedAt = projectileBlockedAt;
    this.ships = ships.map((ship) => createShip(ship));
    this.timeline = new BattleTimeline(config);
    this.projectiles = new Map();
    this.readySkills = new Set();
    this.trace = [];
    this.result = null;
    this._sequence = 0;
  }

  _nextId(prefix) {
    this._sequence += 1;
    return `${this.battleId}:${prefix}:${this._sequence}`;
  }

  getShip(shipId) {
    const ship = this.ships.find((entry) => entry.id === shipId);
    if (!ship) throw new CombatError(COMBAT_REASON.INVALID_SHIP, `未知飞船：${shipId}`);
    return ship;
  }

  markSkillReady(shipId, skill) {
    this.getShip(shipId);
    this.readySkills.add(`${shipId}:${skill.id}`);
    return true;
  }

  scheduleWeapon({ attackerId, targetId, btu }) {
    const attacker = this.getShip(attackerId);
    const target = this.getShip(targetId);
    if (!attacker.weapon) {
      throw new CombatError(COMBAT_REASON.INVALID_WEAPON, `${attackerId} 没有武器。`);
    }
    if (attacker.status !== 'operational') {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, `${attackerId} 已摧毁。`);
    }
    this.timeline.schedule(
      createScheduledEvent({
        id: this._nextId('weapon'),
        btu,
        phase: 'Launch',
        type: 'weapon.launch',
        stableKey: `${attackerId}:${targetId}:${btu}`,
        payload: { attackerId, targetId },
      }),
    );
    return this;
  }

  scheduleSkill({ shipId, targetId, skill, btu }) {
    const ship = this.getShip(shipId);
    const target = this.getShip(targetId);
    if (!this.readySkills.has(`${shipId}:${skill.id}`)) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, `技能尚未 Ready：${skill.id}`);
    }
    if (distance(ship.position, target.position) > skill.range) {
      throw new CombatError(COMBAT_REASON.OUT_OF_RANGE, `技能目标超出射程：${targetId}`);
    }
    this.timeline.schedule(
      createScheduledEvent({
        id: this._nextId('skill'),
        btu,
        phase: 'Impact',
        type: 'skill.release',
        stableKey: `${shipId}:${skill.id}:${btu}`,
        payload: { shipId, targetId, skillId: skill.id, damage: skill.damage, shieldDamage: skill.shieldDamage, range: skill.range },
      }),
    );
    this.readySkills.delete(`${shipId}:${skill.id}`);
    return this;
  }

  scheduleLegacyMelee({ shipId, targetId, damage, stabilityLoss = 1, lockedOriginPosition = null, btu }) {
    this.getShip(shipId);
    this.getShip(targetId);
    this.timeline.schedule(createScheduledEvent({
      id: this._nextId('legacy-melee'),
      btu,
      phase: 'Impact',
      type: 'legacy.player-melee.impact',
      stableKey: `${shipId}:melee:${targetId}:${btu}`,
      payload: { shipId, targetId, damage, stabilityLoss, lockedOriginPosition },
    }));
    return this;
  }

  scheduleLegacySkill({ shipId, plan, btu }) {
    const ship = this.getShip(shipId);
    if (ship.status !== 'operational') {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, `技能施放者不可用：${shipId}`);
    }
    if (!plan || typeof plan.skillId !== 'string' || !Array.isArray(plan.targetEffects)
      || typeof plan.element !== 'string' || !Number.isFinite(plan.cost) || plan.cost < 0) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'Legacy skill plan is invalid.');
    }
    if (!Number.isInteger(btu) || btu <= this.timeline.currentBTU) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, '技能结算时间必须晚于当前 BTU。');
    }
    if ((ship.resources?.[plan.element] ?? 0) < plan.cost) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, '技能资源不足。');
    }
    if (plan.dashLanding) {
      this.timeline.schedule(createScheduledEvent({
        id: this._nextId('legacy-skill-dash'),
        btu,
        phase: 'Movement',
        type: 'legacy.player-skill.dash',
        stableKey: shipId + ':dash:' + plan.skillId + ':' + btu,
        payload: { shipId, landing: plan.dashLanding, skillId: plan.skillId },
      }));
    }
    this.timeline.schedule(createScheduledEvent({
      id: this._nextId('legacy-skill'),
      btu,
      phase: 'Impact',
      type: 'legacy.player-skill.release',
      stableKey: `${shipId}:${plan.skillId}:${btu}`,
      payload: {
        shipId,
        skillId: plan.skillId,
        element: plan.element,
        cost: plan.cost,
        targetEffects: plan.targetEffects,
        coveredTiles: plan.coveredTiles ?? [],
        scorchTiles: plan.scorchTiles ?? [],
        dashLanding: plan.dashLanding ?? null,
        heatRelief: plan.heatRelief ?? 0,
        lockedOriginPosition: plan.lockedOriginPosition ?? null,
      },
    }));
    return this;
  }

  _log(kind, data) {
    this.trace.push(Object.freeze({ kind, btu: this.timeline.currentBTU, ...data }));
  }

  _launch(attackerId, targetId) {
    const attacker = this.getShip(attackerId);
    const target = this.getShip(targetId);
    if (attacker.status !== 'operational' || target.status !== 'operational') {
      this._log('weapon.cancelled', { attackerId, targetId });
      return;
    }
    if (!inWeaponRange(attacker, target)) {
      this._log('weapon.outOfRange', { attackerId, targetId });
      return;
    }
    if (this.lineOfSightAt && !this.lineOfSightAt({
      attacker,
      target,
      from: { ...attacker.position },
      to: { ...target.position },
    })) {
      this._log('weapon.obstructed', { attackerId, targetId });
      return;
    }
    const impactBTU = this.timeline.currentBTU + attacker.weapon.projectileBTU;
    const visibleToTeams = [...new Set([
      attacker.team,
      ...(this.visibilityAt?.({ ship: attacker, position: { ...attacker.position } }) ?? []),
    ])].sort();
    const targetVisibleToTeams = [...new Set([
      target.team,
      ...(this.visibilityAt?.({ ship: target, position: { ...target.position } }) ?? []),
    ])].sort();
    const projectile = createProjectile({
      id: this._nextId('projectile'),
      ownerId: attackerId,
      targetId,
      damage: attacker.weapon.damage,
      shieldDamage: attacker.weapon.shieldDamage,
      launchBTU: this.timeline.currentBTU,
      impactBTU,
      originPosition: { ...attacker.position },
      targetPosition: { ...target.position },
      visibleToTeams,
      targetVisibleToTeams,
    });
    this.projectiles.set(projectile.id, projectile);
    this._log('projectile.launched', {
      projectileId: projectile.id,
      ownerId: attackerId,
      ownerPosition: { ...attacker.position },
      visibleToTeams,
      targetVisibleToTeams,
      targetId,
      impactBTU,
    });
    if (impactBTU > this.timeline.currentBTU) {
      this.timeline.schedule(createScheduledEvent({
        id: this._nextId('projectile-advance'),
        btu: this.timeline.currentBTU + 1,
        phase: 'Impact',
        type: 'projectile.advance',
        stableKey: `${projectile.id}:advance:1`,
        payload: { projectileId: projectile.id },
      }));
    }
    this.timeline.schedule(
      createScheduledEvent({
        id: this._nextId('impact'),
        btu: impactBTU,
        phase: 'Impact',
        type: 'projectile.impact',
        stableKey: `${projectile.id}:impact`,
        payload: { projectileId: projectile.id },
      }),
    );
  }

  _advanceProjectile(projectileId) {
    const projectile = this.projectiles.get(projectileId);
    if (!projectile) return null;
    const advanced = advanceProjectile(projectile, this.timeline.currentBTU);
    const path = projectilePathCells(projectile.position, advanced.position);
    const blockedCell = path.find((position) => this.projectileBlockedAt?.({ position, projectile }) === true);
    if (blockedCell) {
      this.projectiles.delete(projectileId);
      this._log('projectile.blocked', {
        projectileId,
        ownerId: projectile.ownerId,
        targetId: projectile.targetId,
        from: { ...projectile.position },
        attemptedTo: { ...advanced.position },
        blockedAt: blockedCell,
        btu: this.timeline.currentBTU,
      });
      return null;
    }

    // Basic direct-fire rounds strike the first operational hostile ship on
    // their live BTU segment. Friendly ships are transparent unless a future
    // weapon contract explicitly introduces friendly-fire semantics.
    const owner = this.ships.find((ship) => ship.id === projectile.ownerId);
    const struckShip = path
      .map((position) => this.ships
        .filter((ship) => ship.status === 'operational'
          && ship.team !== owner?.team
          && ship.position.x === position.x
          && ship.position.y === position.y
          // The intended target at its locked endpoint is resolved by the
          // ordinary projectile.impact event in this same BTU batch.
          && !(ship.id === projectile.targetId
            && projectile.targetPosition?.x === position.x
            && projectile.targetPosition?.y === position.y))
        .sort((left, right) => left.id.localeCompare(right.id))[0])
      .find(Boolean);
    if (struckShip) {
      this.projectiles.delete(projectileId);
      this._log('projectile.struck-ship', {
        projectileId,
        ownerId: projectile.ownerId,
        targetId: struckShip.id,
        position: { ...struckShip.position },
        btu: this.timeline.currentBTU,
      });
      return createEffect({
        id: projectile.id,
        sourceId: projectile.ownerId,
        targetId: struckShip.id,
        damage: projectile.damage,
        shieldDamage: projectile.shieldDamage,
        btu: this.timeline.currentBTU,
        tags: ['projectile', 'ship-collision'],
      });
    }

    this.projectiles.set(projectileId, advanced);
    this._log('projectile.advanced', {
      projectileId,
      position: { ...advanced.position },
      progressBTU: advanced.flightProgressBTU,
      durationBTU: advanced.flightDurationBTU,
    });
    if (this.timeline.currentBTU < advanced.impactBTU) {
      const nextProgress = advanced.flightProgressBTU + 1;
      this.timeline.schedule(createScheduledEvent({
        id: this._nextId('projectile-advance'),
        btu: this.timeline.currentBTU + 1,
        phase: 'Impact',
        type: 'projectile.advance',
        stableKey: `${projectileId}:advance:${nextProgress}`,
        payload: { projectileId },
      }));
    }
    return null;
  }

  _impactBatch(events) {
    const effects = [];
    for (const event of events) {
      if (event.type === 'projectile.advance') {
        const collisionEffect = this._advanceProjectile(event.payload.projectileId);
        if (collisionEffect) effects.push(collisionEffect);
      }
    }
    const skills = [];
    const legacySkills = [];
    const legacyMelee = [];
    const meleeMisses = [];
    const telegraphs = [];
    const misses = [];
    const cancelledTelegraphs = [];
    for (const event of events) {
      if (event.type === 'projectile.advance') continue;
      if (event.type === 'projectile.impact') {
        const projectile = this.projectiles.get(event.payload.projectileId);
        if (!projectile) continue;
        this.projectiles.delete(projectile.id);
        const target = this.ships.find((ship) => ship.id === projectile.targetId);
        if (!target || target.status !== 'operational') {
          this._log('projectile.missed', { projectileId: projectile.id, ownerId: projectile.ownerId, targetId: projectile.targetId, reason: 'target-destroyed' });
          continue;
        }
        if (projectile.targetPosition
          && (target.position.x !== projectile.targetPosition.x
            || target.position.y !== projectile.targetPosition.y)) {
          this._log('projectile.missed', {
            projectileId: projectile.id,
            ownerId: projectile.ownerId,
            targetId: projectile.targetId,
            reason: 'target-moved',
            aimedPosition: { ...projectile.targetPosition },
            actualPosition: { ...target.position },
          });
          continue;
        }
        effects.push(
          createEffect({
            id: projectile.id,
            sourceId: projectile.ownerId,
            targetId: projectile.targetId,
            damage: projectile.damage,
            shieldDamage: projectile.shieldDamage,
            btu: this.timeline.currentBTU,
            tags: ['projectile'],
          }),
        );
      } else if (event.type === 'enemy.telegraph.impact') {
        const plan = event.payload.plan;
        const source = this.ships.find((ship) => ship.id === plan.enemyId);
        const target = this.ships.find((ship) => ship.id === plan.targetId);
        if (!source || source.status !== 'operational') {
          cancelledTelegraphs.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId, reason: 'source-destroyed' });
          continue;
        }
        if (plan.lockedOriginPosition
          && (source.position.x !== plan.lockedOriginPosition.x
            || source.position.y !== plan.lockedOriginPosition.y)) {
          cancelledTelegraphs.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId, reason: 'source-displaced' });
          continue;
        }
        const available = source.resources?.[plan.element] ?? 0;
        if (available < plan.cost) {
          cancelledTelegraphs.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId, reason: 'resource-unavailable' });
          continue;
        }
        source.resources[plan.element] = available - plan.cost;
        const covered = plan.coveredTiles.some((tile) => tile.x === target?.position.x && tile.y === target?.position.y);
        if (!target || target.status !== 'operational' || !covered) {
          misses.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId });
          continue;
        }
        const effect = createEffect({
          id: this._nextId('telegraph-effect'),
          sourceId: plan.enemyId,
          targetId: plan.targetId,
          damage: plan.damage,
          shieldDamage: 0,
          stabilityLoss: plan.stabilityLoss,
          btu: this.timeline.currentBTU,
          tags: ['enemy-telegraph', plan.skillId],
        });
        effects.push(effect);
        telegraphs.push({ plan, effectId: effect.id, resourceAfter: source.resources[plan.element] });
      } else if (event.type === 'legacy.player-melee.impact') {
        const { shipId, targetId, damage, stabilityLoss, lockedOriginPosition } = event.payload;
        const attacker = this.ships.find((ship) => ship.id === shipId);
        const target = this.ships.find((ship) => ship.id === targetId);
        if (!attacker || attacker.status !== 'operational' || !target || target.status !== 'operational') continue;
        if (lockedOriginPosition
          && (attacker.position.x !== lockedOriginPosition.x
            || attacker.position.y !== lockedOriginPosition.y)) {
          meleeMisses.push({ shipId, targetId, skillId: 'blade', reason: 'source-displaced' });
          continue;
        }
        const adjacent = Math.max(
          Math.abs(attacker.position.x - target.position.x),
          Math.abs(attacker.position.y - target.position.y),
        ) <= 1;
        if (!adjacent) {
          meleeMisses.push({ shipId, targetId, skillId: 'blade' });
          continue;
        }
        const effect = createEffect({
          id: this._nextId('melee-effect'),
          sourceId: shipId,
          targetId,
          damage,
          shieldDamage: 0,
          stabilityLoss,
          btu: this.timeline.currentBTU,
          tags: ['legacy-melee', 'blade'],
        });
        effects.push(effect);
        legacyMelee.push({ shipId, targetId, effectId: effect.id });
      } else if (event.type === 'legacy.player-skill.release') {
        const ship = this.getShip(event.payload.shipId);
        const { skillId, element, cost, targetEffects } = event.payload;
        if (ship.status !== 'operational') {
          this._log('legacy.player-skill.cancelled', { shipId: ship.id, skillId, reason: 'source-destroyed' });
          continue;
        }
        // Blink intentionally relocates the actor in the Movement phase.
        // Validate its landing cell; ordinary skills validate their planned origin.
        const lockedOrigin = event.payload.dashLanding ?? event.payload.lockedOriginPosition;
        if (lockedOrigin && (ship.position.x !== lockedOrigin.x || ship.position.y !== lockedOrigin.y)) {
          this._log('legacy.player-skill.cancelled', { shipId: ship.id, skillId, reason: 'source-displaced' });
          continue;
        }
        const available = ship.resources?.[element] ?? 0;
        if (available < cost) {
          this._log('legacy.player-skill.cancelled', { shipId: ship.id, skillId, reason: 'resource-unavailable' });
          continue;
        }
        ship.resources[element] = available - cost;
        if (Number.isFinite(ship.resources.heat) && event.payload.heatRelief > 0) {
          ship.resources.heat = Math.max(0, ship.resources.heat - event.payload.heatRelief);
        }
        const effectIds = [];
        const missedTargets = [];
        for (const targetEffect of targetEffects) {
          const target = this.ships.find((entry) => entry.id === targetEffect.targetId);
          if (!target || target.status !== 'operational') continue;
          const remainsCovered = (event.payload.coveredTiles ?? []).some((tile) =>
            tile.x === target.position.x && tile.y === target.position.y);
          if (!remainsCovered) { missedTargets.push(target.id); continue; }
          const effect = createEffect({
            id: this._nextId('legacy-skill-effect'),
            sourceId: ship.id,
            targetId: target.id,
            damage: targetEffect.damage,
            shieldDamage: 0,
            stabilityLoss: targetEffect.stabilityLoss ?? 0,
            btu: this.timeline.currentBTU,
            tags: ['legacy-player-skill', skillId],
          });
          effects.push(effect);
          effectIds.push(effect.id);
        }
        legacySkills.push({ event, effectIds, missedTargets, resourceAfter: ship.resources[element] });
      } else if (event.type === 'skill.release') {
        const ship = this.getShip(event.payload.shipId);
        const target = this.getShip(event.payload.targetId);
        if (ship.status !== 'operational' || target.status !== 'operational') {
          this._log('skill.cancelled', { shipId: ship.id, targetId: target.id, skillId: event.payload.skillId });
          continue;
        }
        if (distance(ship.position, target.position) > event.payload.range) {
          this._log('skill.outOfRange', { shipId: ship.id, targetId: target.id, skillId: event.payload.skillId });
          continue;
        }
        const effect = createEffect({
          id: this._nextId('skill-effect'),
          sourceId: ship.id,
          targetId: target.id,
          damage: event.payload.damage,
          shieldDamage: event.payload.shieldDamage,
          btu: this.timeline.currentBTU,
          tags: ['skill', event.payload.skillId],
        });
        effects.push(effect);
        skills.push({ event, effectId: effect.id });
      }
    }
    for (const miss of misses) this._log('enemy.telegraph.missed', miss);
    for (const miss of meleeMisses) this._log('legacy.player-melee.missed', miss);
    for (const cancelled of cancelledTelegraphs) this._log('enemy.telegraph.cancelled', cancelled);
    const sourceVisibility = new Map();
    for (const effect of effects) {
      if (sourceVisibility.has(effect.sourceId)) continue;
      const source = this.ships.find((ship) => ship.id === effect.sourceId);
      if (!source) continue;
      const position = { ...source.position };
      sourceVisibility.set(effect.sourceId, {
        sourceId: source.id,
        position,
        visibleToTeams: this.visibilityAt?.({ ship: source, position }) ?? [],
      });
    }
    const resolution = effects.length > 0 ? resolveEffectBatch({ ships: this.ships, effects }) : { applied: [], destroyed: [] };
    const sourcesByTarget = new Map();
    for (const effect of effects) {
      const sources = sourcesByTarget.get(effect.targetId) ?? new Set();
      sources.add(effect.sourceId);
      sourcesByTarget.set(effect.targetId, sources);
    }
    for (const entry of resolution.applied) {
      const sourceIds = [...(sourcesByTarget.get(entry.targetId) ?? [])].sort();
      this._log('damage.applied', {
        ...entry,
        sourceIds,
        sourceVisibility: sourceIds.map((sourceId) => sourceVisibility.get(sourceId)).filter(Boolean),
      });
    }
    for (const melee of legacyMelee) {
      this._log('legacy.player-melee.hit', melee);
    }
    for (const attack of telegraphs) {
      this._log('enemy.telegraph.hit', {
        enemyId: attack.plan.enemyId,
        targetId: attack.plan.targetId,
        skillId: attack.plan.skillId,
        effectId: attack.effectId,
        resourceAfter: attack.resourceAfter,
      });
    }
    for (const skill of legacySkills) {
      this._log('legacy.player-skill.released', {
        shipId: skill.event.payload.shipId,
        skillId: skill.event.payload.skillId,
        effectIds: skill.effectIds,
        missedTargets: skill.missedTargets,
        resourceAfter: skill.resourceAfter,
      });
    }
    for (const skill of skills) {
      this._log('skill.released', {
        shipId: skill.event.payload.shipId,
        targetId: skill.event.payload.targetId,
        skillId: skill.event.payload.skillId,
        effectId: skill.effectId,
      });
    }
    if (resolution.destroyed.length > 0) {
      this._log('ship.destroyed', { ids: resolution.destroyed });
    }
  }

  applySystemDamage({ targetId, damage, reason, btu = this.timeline.currentBTU } = {}) {
    const target = this.getShip(targetId);
    if (!Number.isFinite(damage) || damage < 0 || typeof reason !== 'string' || !reason) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'System damage requires a target, non-negative damage and reason.');
    }
    if (target.status !== 'operational' || damage === 0) return null;
    const before = { hull: target.hull, status: target.status };
    target.hull = Math.max(0, target.hull - damage);
    if (target.hull === 0) target.status = 'destroyed';
    const applied = Object.freeze({
      targetId,
      sourceId: 'system',
      reason,
      damage: before.hull - target.hull,
      before,
      after: { hull: target.hull, status: target.status },
      bypassedShield: true,
      bypassedDefense: true,
      btu,
    });
    this._log('system.damage.applied', applied);
    if (target.status === 'destroyed') {
      this._log('ship.destroyed', { ids: [targetId], reason });
    }
    const terminal = checkTerminal(this.ships);
    if (terminal.over) {
      this._terminal = terminal;
      this._terminalBTU = this.timeline.currentBTU;
    }
    return applied;
  }

  step() {
    if (this.result) return null;
    if (this._terminal) {
      const terminalWork = new Set([
        'projectile.advance',
        'projectile.impact',
        'enemy.telegraph.impact',
        'legacy.player-skill.release',
        'legacy.player-melee.impact',
      ]);
      while (this.timeline.pendingCount > 0) {
        const nextEvent = this.timeline.peek();
        if (terminalWork.has(nextEvent.type)) break;
        this.timeline.cancel(nextEvent.id);
      }
      if (this.timeline.pendingCount === 0) {
        this._finish(this._terminal);
        return null;
      }
    }
    if (this.timeline.pendingCount === 0) {
      this._finish();
      return null;
    }
    const batch = this.timeline.nextBatch();
    this._log('batch.begin', { batchId: batch.batchId, phase: batch.phase, events: batch.events.length });
    if (batch.phase === 'Launch') {
      for (const event of batch.events) {
        if (event.type === 'weapon.launch') this._launch(event.payload.attackerId, event.payload.targetId);
      }
    } else if (batch.phase === 'Impact') {
      this._impactBatch(batch.events);
      const terminal = checkTerminal(this.ships);
      if (terminal.over) {
        this._terminal = terminal;
        this._terminalBTU = this.timeline.currentBTU;
      }
    }
    this._log('batch.end', { batchId: batch.batchId, phase: batch.phase });
    return batch;
  }

  _finish(terminal = this._terminal ?? checkTerminal(this.ships)) {
    if (this.result) return this.result;
    this.timeline.close();
    this.result = Object.freeze({
      over: terminal.over,
      winner: terminal.winner,
      btu: this.timeline.currentBTU,
      ships: this.ships.map((ship) => ({
        id: ship.id,
        team: ship.team,
        hull: ship.hull,
        shield: ship.shield,
        status: ship.status,
      })),
      trace: this.trace,
    });
    return this.result;
  }

  run() {
    while (!this.result) {
      const batch = this.step();
      if (!batch && !this.result) this._finish();
    }
    return this.result;
  }
}

/**
 * A fixed, deterministic vertical-slice scenario. It is intentionally not a
 * game-balance statement; it proves the combat chain can run end to end.
 */
export function createVerticalSliceSim() {
  const sim = new BattleSim({
    battleId: 'demo-1',
    config: createSimConfig({ roundLength: 20 }),
    ships: [
      {
        id: 'A-1',
        team: 'A',
        hull: 30,
        shield: 10,
        position: { x: 0, y: 0 },
        weapon: { id: 'railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2 },
        defense: { reduction: 2, charges: 1 },
      },
      {
        id: 'B-1',
        team: 'B',
        hull: 26,
        shield: 8,
        position: { x: 4, y: 0 },
        weapon: { id: 'missile', damage: 10, shieldDamage: 10, range: 8, projectileBTU: 3 },
        defense: { reduction: 1, charges: 1 },
      },
    ],
  });

  const skill = createSkill({ id: 'overload', name: '过载齐射', damage: 16, shieldDamage: 12, range: 5 });
  sim.markSkillReady('A-1', skill);
  sim.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1', btu: 2 });
  sim.scheduleWeapon({ attackerId: 'B-1', targetId: 'A-1', btu: 4 });
  sim.scheduleSkill({ shipId: 'A-1', targetId: 'B-1', skill, btu: 8 });
  return sim;
}


export function createFleetDemoSim() {
  const sim = new BattleSim({
    battleId: 'fleet-demo',
    config: createSimConfig({ roundLength: 20 }),
    ships: [
      { id: 'A-1', team: 'A', hull: 34, shield: 12, position: { x: 1, y: 1 }, weapon: { id: 'railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2 }, defense: { reduction: 2, charges: 1 } },
      { id: 'A-2', team: 'A', hull: 22, shield: 8, position: { x: 1, y: 2 }, weapon: { id: 'laser', damage: 8, shieldDamage: 6, range: 5, projectileBTU: 1 }, defense: { reduction: 1, charges: 1 } },
      { id: 'A-3', team: 'A', hull: 18, shield: 5, position: { x: 2, y: 3 }, weapon: { id: 'autocannon', damage: 6, shieldDamage: 4, range: 4, projectileBTU: 1 }, defense: { reduction: 0, charges: 0 } },
      { id: 'B-1', team: 'B', hull: 28, shield: 9, position: { x: 6, y: 1 }, weapon: { id: 'missile', damage: 11, shieldDamage: 9, range: 7, projectileBTU: 3 }, defense: { reduction: 1, charges: 1 } },
      { id: 'B-2', team: 'B', hull: 20, shield: 6, position: { x: 6, y: 2 }, weapon: { id: 'laser', damage: 8, shieldDamage: 6, range: 5, projectileBTU: 1 }, defense: { reduction: 1, charges: 0 } },
      { id: 'B-3', team: 'B', hull: 16, shield: 4, position: { x: 5, y: 3 }, weapon: { id: 'autocannon', damage: 6, shieldDamage: 4, range: 4, projectileBTU: 1 }, defense: { reduction: 0, charges: 0 } },
    ],
  });
  const overload = createSkill({ id: 'overload', name: '过载齐射', damage: 16, shieldDamage: 12, range: 6 });
  const lance = createSkill({ id: 'lance', name: '贯穿 lance', damage: 12, shieldDamage: 18, range: 7 });
  sim.markSkillReady('A-1', overload);
  sim.markSkillReady('A-2', lance);
  const schedule = [
    ['A-1', 'B-1', 2], ['A-2', 'B-2', 3], ['A-3', 'B-3', 3],
    ['B-1', 'A-1', 4], ['B-2', 'A-2', 5], ['B-3', 'A-3', 5],
    ['A-1', 'B-2', 6], ['A-2', 'B-3', 7], ['B-1', 'A-2', 8],
    ['A-3', 'B-3', 9], ['B-3', 'A-3', 10], ['A-1', 'B-3', 11],
  ];
  for (const [attackerId, targetId, btu] of schedule) sim.scheduleWeapon({ attackerId, targetId, btu });
  sim.scheduleSkill({ shipId: 'A-1', targetId: 'B-1', skill: overload, btu: 9 });
  sim.scheduleSkill({ shipId: 'A-2', targetId: 'B-2', skill: lance, btu: 10 });
  return sim;
}

export function runVerticalSlice() {
  return createVerticalSliceSim().run();
}

if (typeof process !== 'undefined' && process.argv?.[1] && import.meta.url === `file://${process.argv[1].replace(/\\/g, '/')}`) {
  const result = runVerticalSlice();
  console.log(JSON.stringify(result, null, 2));
}
