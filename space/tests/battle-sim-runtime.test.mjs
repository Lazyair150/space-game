import test from 'node:test';
import assert from 'node:assert/strict';
import { BattleSim, createSimConfig, createSkill } from '../src/battle/battle-sim.js';
import { createWeapon } from '../src/battle/combat.js';

function sim() {
  return new BattleSim({
    battleId: 't',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 2, y: 2 }, hull: 30, shield: 0, weapon: createWeapon({ id: 'w', damage: 12, shieldDamage: 0, range: 5, projectileBTU: 0 }) },
      { id: 'B', team: 'B', position: { x: 4, y: 2 }, hull: 40, shield: 0 },
    ],
  });
}

test('同一 Impact 批次内的弹体与技能读取同一战前快照并一起结算', () => {
  const battle = sim();
  const skill = createSkill({ id: 's', damage: 16, shieldDamage: 0, range: 5 });
  battle.markSkillReady('A', skill);
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 0 });
  battle.step();
  battle.step();
  const applied = battle.trace.filter((entry) => entry.kind === 'damage.applied');
  assert.equal(applied.length, 1);
  assert.equal(applied[0].damage, 28);
});

test('技能 Ready 在排程后消耗，不能重复释放', () => {
  const battle = sim();
  const skill = createSkill({ id: 's', damage: 5, shieldDamage: 0, range: 5 });
  battle.markSkillReady('A', skill);
  battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 0 });
  assert.throws(
    () => battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 1 }),
    /尚未 Ready/,
  );
});

test('释放时重新检查射程，目标离开后取消', () => {
  const battle = sim();
  const skill = createSkill({ id: 's', damage: 16, shieldDamage: 0, range: 2 });
  battle.markSkillReady('A', skill);
  battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 0 });
  battle.getShip('B').position = { x: 10, y: 2 };
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  assert.equal(battle.trace.some((entry) => entry.kind === 'skill.outOfRange'), true);
  assert.equal(battle.trace.some((entry) => entry.kind === 'skill.released'), false);
});


test('terminal barrier finishes after same-BTU closure and never processes later RoundStart', () => {
  const battle = new BattleSim({
    battleId: 'terminal-barrier',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact', 'RoundStart'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'finisher', damage: 10, shieldDamage: 0, range: 5, projectileBTU: 0 }) },
      { id: 'B', team: 'B', position: { x: 1, y: 0 }, hull: 5, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.timeline.schedule({
    id: 'future-round-start', btu: 20, phase: 'RoundStart',
    type: 'round.start', stableKey: 'round-start:1', payload: { roundIndex: 1 },
  });
  assert.equal(battle.step().phase, 'Launch');
  assert.equal(battle.step().phase, 'Impact');
  assert.equal(battle.result, null);
  assert.equal(battle.step(), null);
  assert.equal(battle.result.over, true);
  assert.equal(battle.result.btu, 0);
  assert.equal(battle.timeline.closed, true);
  assert.equal(battle.trace.some((event) => event.kind === 'round.started'), false);
  assert.throws(() => battle.timeline.schedule({
    id: 'after-terminal', btu: 21, phase: 'RoundStart',
    type: 'round.start', stableKey: 'round-start:after', payload: {},
  }), { code: 'BATTLE_CLOSED' });
});


test('weapon launch rechecks line of sight and cancels if terrain becomes obstructed', () => {
  let blocked = false;
  const battle = new BattleSim({
    battleId: 'weapon-los-recheck',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    lineOfSightAt: () => !blocked,
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 12, shieldDamage: 0, range: 5, projectileBTU: 1 }) },
      { id: 'B', team: 'B', position: { x: 2, y: 0 }, hull: 40, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  blocked = true;
  assert.equal(battle.step().phase, 'Launch');
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.trace.some((event) => event.kind === 'weapon.obstructed'), true);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.launched'), false);
});


test('projectiles advance through deterministic intermediate BTU positions before impact', () => {
  const battle = new BattleSim({
    battleId: 'projectile-flight',
    config: createSimConfig({ roundLength: 20 }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  assert.equal(battle.step().phase, 'Launch');
  const projectile = [...battle.projectiles.values()][0];
  assert.deepEqual(projectile.position, { x: 0, y: 0 });
  assert.equal(projectile.impactBTU, 3);

  assert.equal(battle.step().phase, 'Impact');
  assert.deepEqual(battle.projectiles.get(projectile.id).position, { x: 2, y: 0 });
  assert.equal(battle.getShip('B').hull, 30);

  assert.equal(battle.step().phase, 'Impact');
  assert.deepEqual(battle.projectiles.get(projectile.id).position, { x: 4, y: 0 });
  assert.equal(battle.getShip('B').hull, 30);

  assert.equal(battle.step().phase, 'Impact');
  assert.equal(battle.projectiles.has(projectile.id), false);
  assert.equal(battle.getShip('B').hull, 20);
  assert.equal(battle.trace.filter((event) => event.kind === 'projectile.advanced').length, 3);
});

test('projectile uses launch-time target position and misses if target moves during flight', () => {
  const battle = new BattleSim({
    battleId: 'projectile-target-moves',
    config: createSimConfig({ roundLength: 20 }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 2 }) },
      { id: 'B', team: 'B', position: { x: 4, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').position = { x: 4, y: 1 };
  battle.step();
  battle.step();
  assert.equal(battle.getShip('B').hull, 30);
  assert.equal(battle.projectiles.size, 0);
  assert.equal(
    battle.trace.some((event) => event.kind === 'projectile.missed'
      && event.reason === 'target-moved' && event.ownerId === 'A'),
    true,
  );
});

test('launched projectile continues after its firing ship is destroyed', () => {
  const battle = new BattleSim({
    battleId: 'projectile-owner-destroyed',
    config: createSimConfig({ roundLength: 20 }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 2 }) },
      { id: 'B', team: 'B', position: { x: 4, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('A').status = 'destroyed';
  battle.step();
  assert.equal(battle.projectiles.size, 1);
  battle.step();
  assert.equal(battle.getShip('B').hull, 20);
  assert.equal(battle.projectiles.size, 0);
});


test('projectile strikes the first live hostile ship that enters its BTU path', () => {
  const battle = new BattleSim({
    battleId: 'projectile-moving-ship-collision',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
      { id: 'C', team: 'B', position: { x: 7, y: 2 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  // The interceptor moves into the next live projectile segment after Launch.
  battle.getShip('C').position = { x: 3, y: 0 };
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('C').hull, 20);
  assert.equal(battle.getShip('B').hull, 30);
  const collision = battle.trace.find((event) => event.kind === 'projectile.struck-ship');
  assert.ok(collision);
  assert.equal(collision.targetId, 'C');
  assert.deepEqual(collision.position, { x: 3, y: 0 });
});

test('projectile passes through friendly ships and still reaches its locked hostile target', () => {
  const battle = new BattleSim({
    battleId: 'projectile-friendly-transparent',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
      { id: 'C', team: 'A', position: { x: 3, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  assert.equal(battle.projectiles.size, 1);
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('C').hull, 30);
  assert.equal(battle.getShip('B').hull, 20);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.struck-ship'), false);
});

test('active defense opens no response window and spends no charge without an eligible threat', () => {
  const battle = new BattleSim({
    battleId: 'interception-no-threat',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    interceptionProviders: [{
      providerId: 'pd-a', shipId: 'A', radius: 1, responseBTU: 1,
      charges: 2, capacityPerWindow: 1,
    }],
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0 },
      { id: 'B', team: 'B', position: { x: 6, y: 3 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'C', team: 'A', position: { x: 0, y: 3 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'B', targetId: 'C', btu: 0 });
  battle.step();
  battle.step();
  battle.step();
  assert.equal(battle.interceptionProviders.get('pd-a').charges, 2);
  assert.equal(battle.trace.some((event) => event.kind === 'interception.window-opened'), false);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.intercepted'), false);
});

test('active defense batches same-window threats and applies deterministic capacity priority', () => {
  const battle = new BattleSim({
    battleId: 'interception-multi-threat',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    interceptionProviders: [{
      providerId: 'pd-a', shipId: 'A', radius: 5, responseBTU: 1,
      charges: 2, capacityPerWindow: 1,
    }],
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 50, shield: 0 },
      { id: 'B-weak', team: 'B', position: { x: 8, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'weak', damage: 5, shieldDamage: 2, range: 10, projectileBTU: 4 }) },
      { id: 'B-strong', team: 'B', position: { x: 8, y: 1 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'strong', damage: 12, shieldDamage: 4, range: 10, projectileBTU: 4 }) },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'B-weak', targetId: 'A', btu: 0 });
  battle.scheduleWeapon({ attackerId: 'B-strong', targetId: 'A', btu: 0 });
  battle.step();
  battle.step();
  battle.step();
  const opened = battle.trace.filter((event) => event.kind === 'interception.window-opened');
  assert.equal(opened.length, 1);
  assert.equal(opened[0].projectileIds.length, 1);
  battle.step();
  const intercepted = battle.trace.filter((event) => event.kind === 'projectile.intercepted');
  assert.equal(intercepted.length, 1);
  assert.equal(intercepted[0].ownerId, 'B-strong');
  assert.equal(battle.interceptionProviders.get('pd-a').charges, 1);
  assert.equal(battle.projectiles.size, 1);
});

test('active defense arbitration is invariant to same-BTU weapon command insertion order', () => {
  const run = (attackerOrder) => {
    const battle = new BattleSim({
      battleId: 'interception-order-independent',
      config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
      interceptionProviders: [{
        providerId: 'pd-a', shipId: 'A', radius: 5, responseBTU: 1,
        charges: 1, capacityPerWindow: 1,
      }],
      ships: [
        { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 50, shield: 0 },
        { id: 'B-weak', team: 'B', position: { x: 8, y: 0 }, hull: 30, shield: 0,
          weapon: createWeapon({ id: 'weak', damage: 5, shieldDamage: 2, range: 10, projectileBTU: 4 }) },
        { id: 'B-strong', team: 'B', position: { x: 8, y: 1 }, hull: 30, shield: 0,
          weapon: createWeapon({ id: 'strong', damage: 12, shieldDamage: 4, range: 10, projectileBTU: 4 }) },
      ],
    });
    for (const attackerId of attackerOrder) battle.scheduleWeapon({ attackerId, targetId: 'A', btu: 0 });
    battle.step();
    battle.step();
    battle.step();
    battle.step();
    return {
      interceptedOwner: battle.trace.find((event) => event.kind === 'projectile.intercepted')?.ownerId,
      windowCount: battle.trace.filter((event) => event.kind === 'interception.window-opened').length,
      interceptionCount: battle.trace.filter((event) => event.kind === 'projectile.intercepted').length,
    };
  };
  const forward = run(['B-weak', 'B-strong']);
  const reverse = run(['B-strong', 'B-weak']);
  assert.deepEqual(forward, reverse);
  assert.equal(forward.interceptedOwner, 'B-strong');
  assert.equal(forward.windowCount, 1);
  assert.equal(forward.interceptionCount, 1);
});

test('overlapping providers obey priority and a failed provider is not silently substituted', () => {
  const battle = new BattleSim({
    battleId: 'interception-no-provider-substitution',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    interceptionProviders: [
      { providerId: 'pd-priority', shipId: 'A', radius: 5, responseBTU: 1,
        charges: 1, capacityPerWindow: 1, priority: 10 },
      { providerId: 'pd-fallback', shipId: 'A2', radius: 5, responseBTU: 1,
        charges: 1, capacityPerWindow: 1, priority: 1 },
    ],
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0 },
      { id: 'A2', team: 'A', position: { x: 0, y: 1 }, hull: 30, shield: 0 },
      { id: 'B', team: 'B', position: { x: 8, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 10, projectileBTU: 4 }) },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'B', targetId: 'A', btu: 0 });
  battle.step();
  battle.step();
  battle.step();
  const opened = battle.trace.filter((event) => event.kind === 'interception.window-opened');
  assert.deepEqual(opened.map((event) => event.providerId), ['pd-priority']);
  battle.getShip('A').status = 'destroyed';
  battle.step();
  assert.equal(battle.trace.some((event) => event.kind === 'interception.unavailable'
    && event.providerId === 'pd-priority'), true);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.intercepted'), false);
  assert.equal(battle.interceptionProviders.get('pd-priority').charges, 1);
  assert.equal(battle.interceptionProviders.get('pd-fallback').charges, 1);
  battle.step();
  assert.equal(battle.trace.some((event) => event.kind === 'interception.window-opened'
    && event.providerId === 'pd-fallback'), false);
});

test('active defense does not intercept or spend a charge when response completes at the impact deadline', () => {
  const battle = new BattleSim({
    battleId: 'interception-late-response',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    interceptionProviders: [{
      providerId: 'pd-a', shipId: 'A', radius: 5, responseBTU: 2,
      charges: 1, capacityPerWindow: 1,
    }],
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0 },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'B', targetId: 'A', btu: 0 });
  battle.step();
  battle.step();
  assert.equal(battle.trace.some((event) => event.kind === 'interception.window-opened'), true);
  battle.step();
  battle.step();
  assert.equal(battle.interceptionProviders.get('pd-a').charges, 1);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.intercepted'), false);
  assert.equal(battle.getShip('A').hull, 20);
});

test('active defense fails closed when its provider ship is destroyed before response completion', () => {
  const battle = new BattleSim({
    battleId: 'interception-provider-failure',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    interceptionProviders: [{
      providerId: 'pd-a', shipId: 'A', radius: 5, responseBTU: 1,
      charges: 2, capacityPerWindow: 1,
    }],
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0 },
      { id: 'B', team: 'B', position: { x: 8, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 10, projectileBTU: 4 }) },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'B', targetId: 'A', btu: 0 });
  battle.step();
  battle.step();
  battle.step();
  assert.equal(battle.trace.some((event) => event.kind === 'interception.window-opened'), true);
  battle.getShip('A').status = 'destroyed';
  battle.step();
  assert.equal(battle.interceptionProviders.get('pd-a').charges, 2);
  assert.equal(battle.trace.some((event) => event.kind === 'interception.unavailable'
    && event.reason === 'provider-ship-unavailable'), true);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.intercepted'), false);
  assert.equal(battle.projectiles.size, 1);
});

test('weapon guidance configuration accepts only direct or homing modes and nonnegative lock range', () => {
  assert.throws(() => createWeapon({
    id: 'invalid-guidance', damage: 1, range: 5, guidanceMode: 'teleport',
  }), /guidanceMode/);
  assert.throws(() => createWeapon({
    id: 'negative-guidance-range', damage: 1, range: 5, guidanceMode: 'homing', guidanceRange: -1,
  }), /guidanceRange/);
  assert.equal(createWeapon({
    id: 'default-guidance', damage: 1, range: 5,
  }).guidanceMode, 'direct');
});

test('homing projectile updates its target lock and steers to the target position at Impact', () => {
test('homing projectile tracks a moving target while guidance remains valid', () => {
  const battle = new BattleSim({
    battleId: 'homing-projectile-tracks-target',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').position = { x: 6, y: 1 };
  battle.step();
  let projectile = [...battle.projectiles.values()][0];
  assert.equal(projectile.guidanceMode, 'homing');
  assert.equal(projectile.guidanceState, 'locked');
  assert.deepEqual(projectile.targetPosition, { x: 6, y: 1 });
  assert.ok(projectile.position.y > 0);
  battle.step();
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 20);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.lock-lost'), false);
});

test('homing projectile loses lock outside guidance range and continues on its last heading', () => {
  const battle = new BattleSim({
    battleId: 'homing-projectile-range-lock-loss',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 15,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 8 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').position = { x: 12, y: 0 };
  battle.step();
  let projectile = [...battle.projectiles.values()][0];
  assert.equal(projectile.guidanceState, 'lost');
  assert.deepEqual(projectile.position, { x: 2, y: 0 });
  assert.deepEqual(projectile.targetPosition, { x: 6, y: 0 });
  assert.equal(battle.trace.find((event) => event.kind === 'projectile.lock-lost')?.reason,
    'guidance-range-exceeded');
  battle.step();
  projectile = [...battle.projectiles.values()][0];
  assert.deepEqual(projectile.position, { x: 4, y: 0 });
  assert.equal(projectile.guidanceState, 'lost');
});

test('homing projectile misses at its fixed Impact deadline when it cannot catch a moving target', () => {
  const battle = new BattleSim({
    battleId: 'homing-projectile-shortfall',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').position = { x: 6, y: 1 };
  battle.step();
  battle.getShip('B').position = { x: 6, y: 2 };
  battle.step();
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 30);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.missed'
    && event.reason === 'projectile-shortfall'), true);
});

test('homing projectile loses lock when line of sight is broken and does not reacquire', () => {
  let visible = true;
  const battle = new BattleSim({
    battleId: 'homing-projectile-los-lock-loss',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    lineOfSightAt: () => visible,
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  visible = false;
  battle.step();
  assert.equal([...battle.projectiles.values()][0].guidanceState, 'lost');
  assert.equal(battle.trace.find((event) => event.kind === 'projectile.lock-lost')?.reason,
    'line-of-sight-lost');
  visible = true;
  battle.step();
  assert.equal([...battle.projectiles.values()][0].guidanceState, 'lost');
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 20);
  assert.equal(battle.trace.filter((event) => event.kind === 'projectile.lock-lost').length, 1);
});

test('homing projectile loses lock when its target is destroyed but remains in flight', () => {
  const battle = new BattleSim({
    battleId: 'homing-projectile-target-destroyed',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').status = 'destroyed';
  battle.step();
  assert.equal([...battle.projectiles.values()][0].guidanceState, 'lost');
  assert.equal(battle.trace.find((event) => event.kind === 'projectile.lock-lost')?.reason,
    'target-destroyed');
  assert.equal(battle.projectiles.size, 1);
});

test('projectile is destroyed when its BTU segment crosses blocking terrain', () => {
  const blocked = new Set(['1,0']);
  const battle = new BattleSim({
    battleId: 'projectile-terrain-collision',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    projectileBlockedAt: ({ position }) => blocked.has(`${position.x},${position.y}`),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  assert.equal(battle.projectiles.size, 1);
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 30);
  const collision = battle.trace.find((event) => event.kind === 'projectile.blocked');
  assert.ok(collision);
  assert.deepEqual(collision.blockedAt, { x: 1, y: 0 });
  assert.equal(collision.ownerId, 'A');
  battle.step();
  battle.step();
  assert.equal(battle.getShip('B').hull, 30);
});

test('projectile flight rechecks dynamic terrain obstruction on every BTU segment', () => {
  const blocked = new Set();
  const battle = new BattleSim({
    battleId: 'projectile-dynamic-obstruction',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    projectileBlockedAt: ({ position }) => blocked.has(`${position.x},${position.y}`),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  const projectile = [...battle.projectiles.values()][0];
  assert.deepEqual(projectile.position, { x: 2, y: 0 });
  blocked.add('3,0');
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 30);
  assert.equal(
    battle.trace.some((event) => event.kind === 'projectile.blocked'
      && event.blockedAt.x === 3 && event.btu === 2),
    true,
  );
});


test('projectile supercover collision detects terrain touched at a diagonal corner', () => {
  const blocked = new Set(['1,0']);
  const battle = new BattleSim({
    battleId: 'projectile-diagonal-corner',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    projectileBlockedAt: ({ position }) => blocked.has(`${position.x},${position.y}`),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 2 }) },
      { id: 'B', team: 'B', position: { x: 2, y: 2 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.deepEqual(
    battle.trace.find((event) => event.kind === 'projectile.blocked')?.blockedAt,
    { x: 1, y: 0 },
  );
  assert.equal(battle.getShip('B').hull, 30);
});

  const battle = new BattleSim({
    battleId: 'homing-projectile-tracks-target',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').position = { x: 6, y: 1 };
  battle.step();
  let projectile = [...battle.projectiles.values()][0];
  assert.equal(projectile.guidanceMode, 'homing');
  assert.equal(projectile.guidanceState, 'locked');
  assert.deepEqual(projectile.targetPosition, { x: 6, y: 1 });
  assert.ok(projectile.position.y > 0);
  battle.step();
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 20);
  assert.equal(battle.trace.some((event) => event.kind === 'projectile.lock-lost'), false);
});

test('homing projectile loses lock outside guidance range and continues on its last heading', () => {
  const battle = new BattleSim({
    battleId: 'homing-projectile-range-lock-loss',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 15,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 8 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').position = { x: 12, y: 0 };
  battle.step();
  let projectile = [...battle.projectiles.values()][0];
  assert.equal(projectile.guidanceState, 'lost');
  assert.deepEqual(projectile.position, { x: 2, y: 0 });
  assert.deepEqual(projectile.targetPosition, { x: 6, y: 0 });
  assert.equal(battle.trace.find((event) => event.kind === 'projectile.lock-lost')?.reason,
    'guidance-range-exceeded');
  battle.step();
  projectile = [...battle.projectiles.values()][0];
  assert.deepEqual(projectile.position, { x: 4, y: 0 });
  assert.equal(projectile.guidanceState, 'lost');
});

test('homing projectile loses lock when line of sight is broken and does not reacquire', () => {
  let visible = true;
  const battle = new BattleSim({
    battleId: 'homing-projectile-los-lock-loss',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    lineOfSightAt: () => visible,
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  visible = false;
  battle.step();
  assert.equal([...battle.projectiles.values()][0].guidanceState, 'lost');
  assert.equal(battle.trace.find((event) => event.kind === 'projectile.lock-lost')?.reason,
    'line-of-sight-lost');
  visible = true;
  battle.step();
  assert.equal([...battle.projectiles.values()][0].guidanceState, 'lost');
});

test('homing projectile loses lock when its target is destroyed but remains in flight', () => {
  const battle = new BattleSim({
    battleId: 'homing-projectile-target-destroyed',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.getShip('B').status = 'destroyed';
  battle.step();
  assert.equal([...battle.projectiles.values()][0].guidanceState, 'lost');
  assert.equal(battle.trace.find((event) => event.kind === 'projectile.lock-lost')?.reason,
    'target-destroyed');
  assert.equal(battle.projectiles.size, 1);
});

test('projectile is destroyed when its BTU segment crosses blocking terrain', () => {
  const blocked = new Set(['1,0']);
  const battle = new BattleSim({
    battleId: 'projectile-terrain-collision',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    projectileBlockedAt: ({ position }) => blocked.has(`${position.x},${position.y}`),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  assert.equal(battle.projectiles.size, 1);
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 30);
  const collision = battle.trace.find((event) => event.kind === 'projectile.blocked');
  assert.ok(collision);
  assert.deepEqual(collision.blockedAt, { x: 1, y: 0 });
  assert.equal(collision.ownerId, 'A');
  battle.step();
  battle.step();
  assert.equal(battle.getShip('B').hull, 30);
});

test('projectile flight rechecks dynamic terrain obstruction on every BTU segment', () => {
  const blocked = new Set();
  const battle = new BattleSim({
    battleId: 'projectile-dynamic-obstruction',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    projectileBlockedAt: ({ position }) => blocked.has(`${position.x},${position.y}`),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 3 }) },
      { id: 'B', team: 'B', position: { x: 6, y: 0 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  const projectile = [...battle.projectiles.values()][0];
  assert.deepEqual(projectile.position, { x: 2, y: 0 });
  blocked.add('3,0');
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.equal(battle.getShip('B').hull, 30);
  assert.equal(
    battle.trace.some((event) => event.kind === 'projectile.blocked'
      && event.blockedAt.x === 3 && event.btu === 2),
    true,
  );
});


test('projectile supercover collision detects terrain touched at a diagonal corner', () => {
  const blocked = new Set(['1,0']);
  const battle = new BattleSim({
    battleId: 'projectile-diagonal-corner',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    projectileBlockedAt: ({ position }) => blocked.has(`${position.x},${position.y}`),
    ships: [
      { id: 'A', team: 'A', position: { x: 0, y: 0 }, hull: 30, shield: 0,
        weapon: createWeapon({ id: 'w', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 2 }) },
      { id: 'B', team: 'B', position: { x: 2, y: 2 }, hull: 30, shield: 0 },
    ],
  });
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  assert.equal(battle.projectiles.size, 0);
  assert.deepEqual(
    battle.trace.find((event) => event.kind === 'projectile.blocked')?.blockedAt,
    { x: 1, y: 0 },
  );
  assert.equal(battle.getShip('B').hull, 30);
});
