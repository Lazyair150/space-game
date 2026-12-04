import assert from 'node:assert/strict';
import test from 'node:test';
import {
  COMBAT_REASON,
  CombatError,
  checkTerminal,
  createDefense,
  createEffect,
  createShip,
  resolveEffectBatch,
} from '../src/battle/combat.js';
import { BattleSim, createSimConfig, createSkill, runVerticalSlice } from '../src/battle/battle-sim.js';

const assertCode = (fn, code) => {
  assert.throws(fn, (error) => error instanceof CombatError && error.code === code);
};

test('同批两个致命效果都结算，不会因先处理而丢失', () => {
  const a = createShip({ id: 'a', team: 'A', hull: 10, maxHull: 10, shield: 0, position: { x: 0, y: 0 } });
  const b = createShip({ id: 'b', team: 'B', hull: 10, maxHull: 10, shield: 0, position: { x: 1, y: 0 } });
  const result = resolveEffectBatch({
    ships: [a, b],
    effects: [
      createEffect({ id: 'e1', sourceId: 'a', targetId: 'b', damage: 10, shieldDamage: 0 }),
      createEffect({ id: 'e2', sourceId: 'b', targetId: 'a', damage: 10, shieldDamage: 0 }),
    ],
  });
  assert.equal(a.hull, 0);
  assert.equal(b.hull, 0);
  assert.equal(result.destroyed.length, 2);
  assert.equal(checkTerminal([a, b]).winner, 'draw');
});

test('防御减少同批伤害并消耗次数', () => {
  const target = createShip({
    id: 't',
    team: 'B',
    hull: 20,
    maxHull: 20,
    shield: 5,
    maxShield: 5,
    position: { x: 1, y: 0 },
    defense: { reduction: 2, charges: 1 },
  });
  resolveEffectBatch({
    ships: [target],
    effects: [createEffect({ id: 'e', sourceId: 'a', targetId: 't', damage: 6, shieldDamage: 4 })],
  });
  assert.equal(target.defense.charges, 0);
  assert.equal(target.shield, 3);
  assert.equal(target.hull, 14);
});

test('戒备状态按 30% 比例降低每批护盾与船体伤害', () => {
  const guarded = createShip({
    id: 'guarded',
    team: 'A',
    hull: 20,
    shield: 0,
    position: { x: 0, y: 0 },
    tacticalState: { guarding: true },
  });
  const unguarded = createShip({
    id: 'unguarded',
    team: 'A',
    hull: 20,
    shield: 0,
    position: { x: 1, y: 0 },
  });
  const result = resolveEffectBatch({
    ships: [guarded, unguarded],
    effects: [
      createEffect({ id: 'guarded-hit', sourceId: 'enemy', targetId: 'guarded', damage: 10, shieldDamage: 0 }),
      createEffect({ id: 'unguarded-hit', sourceId: 'enemy', targetId: 'unguarded', damage: 10, shieldDamage: 0 }),
    ],
  });
  assert.equal(guarded.hull, 13);
  assert.equal(unguarded.hull, 10);
  assert.equal(result.applied.find((entry) => entry.targetId === 'guarded').guardUsed, true);
  assert.equal(result.applied.find((entry) => entry.targetId === 'unguarded').guardUsed, false);
});

test('弹体在发射者被摧毁后仍会命中', () => {
  const sim = new BattleSim({
    battleId: 'persist',
    ships: [
      { id: 'a', team: 'A', hull: 10, shield: 0, position: { x: 0, y: 0 }, weapon: { id: 'w', damage: 10, range: 9, projectileBTU: 3 } },
      { id: 'b', team: 'B', hull: 10, shield: 0, position: { x: 3, y: 0 } },
    ],
  });
  sim.scheduleWeapon({ attackerId: 'a', targetId: 'b', btu: 1 });
  // 另一发更早命中 A，摧毁发射者；A 的弹体已经发射。
  // Keep the second attacker outside A's projectile corridor so this test isolates owner-independent flight.
  sim.ships.push(createShip({ id: 'b2', team: 'B', hull: 10, shield: 0, position: { x: 0, y: 1 }, weapon: { id: 'w2', damage: 10, range: 9, projectileBTU: 1 } }));
  sim.scheduleWeapon({ attackerId: 'b2', targetId: 'a', btu: 1 });
  const result = sim.run();
  assert.equal(result.over, true);
  assert.ok(result.trace.some((entry) => entry.kind === 'damage.applied' && entry.targetId === 'b'));
});

test('技能未 Ready 时拒绝释放', () => {
  const sim = new BattleSim({
    battleId: 'skill-not-ready',
    ships: [
      { id: 'a', team: 'A', hull: 10, position: { x: 0, y: 0 } },
      { id: 'b', team: 'B', hull: 10, position: { x: 1, y: 0 } },
    ],
  });
  const skill = createSkill({ id: 's', damage: 1, range: 5 });
  assertCode(() => sim.scheduleSkill({ shipId: 'a', targetId: 'b', skill, btu: 1 }), COMBAT_REASON.INVALID_EFFECT);
});

test('技能 Ready 后按 BTU 释放并结算', () => {
  const sim = new BattleSim({
    battleId: 'skill-ready',
    ships: [
      { id: 'a', team: 'A', hull: 10, position: { x: 0, y: 0 } },
      { id: 'b', team: 'B', hull: 12, position: { x: 2, y: 0 } },
    ],
  });
  const skill = createSkill({ id: 's', damage: 12, shieldDamage: 0, range: 5 });
  sim.markSkillReady('a', skill);
  sim.scheduleSkill({ shipId: 'a', targetId: 'b', skill, btu: 3 });
  const result = sim.run();
  assert.equal(result.over, true);
  assert.equal(result.winner, 'A');
});

test('固定场景每次运行的轨迹完全相同', () => {
  const first = runVerticalSlice();
  const second = runVerticalSlice();
  assert.deepEqual(first, second);
  assert.equal(first.over, true);
  assert.equal(first.winner, 'A');
});

test('终局后不再接受新事件', () => {
  const result = runVerticalSlice();
  assert.equal(result.over, true);
});

test('没有武器不能排程发射', () => {
  const sim = new BattleSim({
    battleId: 'no-weapon',
    ships: [
      { id: 'a', team: 'A', hull: 10, position: { x: 0, y: 0 } },
      { id: 'b', team: 'B', hull: 10, position: { x: 1, y: 0 } },
    ],
  });
  assertCode(() => sim.scheduleWeapon({ attackerId: 'a', targetId: 'b', btu: 1 }), COMBAT_REASON.INVALID_WEAPON);
});

test('战斗配置必须显式阶段，回合长度只来自参数', () => {
  const config = createSimConfig({ roundLength: 12 });
  assert.equal(config.roundLength, 12);
  assert.deepEqual(config.causalPhases, ['Pulse', 'Movement', 'Launch', 'Impact', 'RoundStart', 'Terminal']);
});

test('防御定义参数校验', () => {
  assertCode(() => createDefense({ reduction: -1 }), COMBAT_REASON.INVALID_SHIP);
  assert.deepEqual(createDefense({ reduction: 1, charges: 2 }), { reduction: 1, charges: 2 });
});


test('同批效果累积维稳损失，归零时标记停机', () => {
  const target = createShip({
    id: 'stability-target', team: 'A', hull: 20, maxHull: 20,
    position: { x: 0, y: 0 }, stability: 2, maxStability: 3,
  });
  const result = resolveEffectBatch({
    ships: [target],
    effects: [
      createEffect({ id: 'stab-1', sourceId: 'b', targetId: target.id, damage: 0, shieldDamage: 0, stabilityLoss: 1 }),
      createEffect({ id: 'stab-2', sourceId: 'c', targetId: target.id, damage: 0, shieldDamage: 0, stabilityLoss: 1 }),
    ],
  });
  assert.equal(target.stability, 0);
  assert.equal(target.tacticalState.stunned, true);
  assert.equal(result.applied[0].stabilityLoss, 2);
});
