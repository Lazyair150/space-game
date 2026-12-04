import assert from 'node:assert/strict';
import {
  CAPABILITY_STATUS,
  CapabilityProfile,
  POOL_KIND,
  RESERVATION_STATE,
  RESOURCE_REASON,
  ResourceError,
  ResourceBook,
  createCapabilityProvision,
  createResourcePool
} from '../src/battle/resources.js';

const tests = [];
let failed = 0;

function test(name, fn) {
  tests.push({ name, fn });
}

function assertCode(fn, code) {
  assert.throws(fn, (error) => {
    assert.ok(error instanceof ResourceError, `expected ResourceError, got ${error}`);
    assert.equal(error.code, code);
    return true;
  });
}

function inventory(capacity = 5) {
  return new ResourceBook([
    createResourcePool({ id: 'ammo', kind: POOL_KIND.Inventory, capacity, unit: 'round' })
  ]);
}

function capacity(capacity = 2) {
  return new ResourceBook([
    createResourcePool({ id: 'launcher', kind: POOL_KIND.Capacity, capacity, unit: 'slot' })
  ]);
}

function exclusive() {
  return new ResourceBook([
    createResourcePool({ id: 'radar', kind: POOL_KIND.Exclusive, capacity: 1, unit: 'lease' })
  ]);
}

test('资源池必须显式声明类型、容量与唯一 id', () => {
  assert.throws(() => createResourcePool({ id: '', kind: POOL_KIND.Inventory, capacity: 1 }), /id/);
  assert.throws(() => createResourcePool({ id: 'x', kind: 'nope', capacity: 1 }), /未知资源池类型/);
  assert.throws(() => createResourcePool({ id: 'x', kind: POOL_KIND.Inventory, capacity: 0 }), /capacity/);
  assert.throws(() => createResourcePool({ id: 'x', kind: POOL_KIND.Exclusive, capacity: 2 }), /capacity 必须为 1/);
  const book = new ResourceBook([createResourcePool({ id: 'x', kind: POOL_KIND.Inventory, capacity: 1 })]);
  assert.equal(book.pool('x').available, 1);
  assertCode(() => book.pool('missing'), RESOURCE_REASON.UnknownPool);
});

test('库存型预留、提交、释放遵循预留账本', () => {
  const book = inventory(5);
  const reservation = book.reserve({ id: 'r1', poolId: 'ammo', actionId: 'a1', phaseId: 'p1', amount: 2 });
  assert.equal(reservation.state, RESERVATION_STATE.Active);
  assert.equal(book.available('ammo'), 3);
  book.commit('r1');
  assert.equal(book.reservation('r1').state, RESERVATION_STATE.Committed);
  assert.equal(book.available('ammo'), 3);
  assertCode(() => book.release('r1'), RESOURCE_REASON.InvalidState);
});

test('库存型预留释放后恢复可用量', () => {
  const book = inventory(5);
  book.reserve({ id: 'r1', poolId: 'ammo', amount: 4 });
  book.release('r1');
  assert.equal(book.reservation('r1').state, RESERVATION_STATE.Released);
  assert.equal(book.available('ammo'), 5);
});

test('库存型不足时拒绝且零副作用', () => {
  const book = inventory(2);
  assertCode(
    () => book.reserve({ id: 'r1', poolId: 'ammo', amount: 3 }),
    RESOURCE_REASON.InsufficientCapacity
  );
  assert.equal(book.available('ammo'), 2);
  assertCode(() => book.reservation('r1'), RESOURCE_REASON.InvalidReservation);
});

test('容量型允许不重叠区间，拒绝重叠超容量', () => {
  const book = capacity(2);
  book.reserve({ id: 'r1', poolId: 'launcher', amount: 1, fromBTU: 0, untilBTU: 10 });
  book.reserve({ id: 'r2', poolId: 'launcher', amount: 1, fromBTU: 10, untilBTU: 20 });
  assert.equal(book.available('launcher', 0, 10), 1);
  assert.equal(book.available('launcher', 10, 20), 1);
  assert.equal(book.available('launcher', 0, 20), 1);
  const r3 = book.reserve({ id: 'r3', poolId: 'launcher', amount: 1, fromBTU: 5, untilBTU: 15 });
  assert.equal(r3.amount, 1);
  assert.equal(book.available('launcher', 5, 15), 0);
  assertCode(
    () => book.reserve({ id: 'r4', poolId: 'launcher', amount: 1, fromBTU: 5, untilBTU: 15 }),
    RESOURCE_REASON.InsufficientCapacity
  );
});

test('容量型提交后仍占用区间，释放后恢复', () => {
  const book = capacity(2);
  book.reserve({ id: 'r1', poolId: 'launcher', amount: 2, fromBTU: 0, untilBTU: 10 });
  book.commit('r1');
  assert.equal(book.available('launcher', 0, 10), 0);
  book.release('r1');
  assert.equal(book.available('launcher', 0, 10), 2);
});

test('独占型拒绝重叠租约，允许首尾相接', () => {
  const book = exclusive();
  book.reserve({ id: 'r1', poolId: 'radar', fromBTU: 0, untilBTU: 10 });
  assertCode(
    () => book.reserve({ id: 'r2', poolId: 'radar', fromBTU: 5, untilBTU: 15 }),
    RESOURCE_REASON.ExclusiveConflict
  );
  book.reserve({ id: 'r3', poolId: 'radar', fromBTU: 10, untilBTU: 20 });
  assert.equal(book.available('radar', 0, 10), 0);
  assert.equal(book.available('radar', 10, 20), 0);
});

test('批量预留在任一失败时保持原子性', () => {
  const book = capacity(2);
  assertCode(
    () =>
      book.reserveBatch([
        { id: 'r1', poolId: 'launcher', amount: 1, fromBTU: 0, untilBTU: 10 },
        { id: 'r2', poolId: 'launcher', amount: 2, fromBTU: 0, untilBTU: 10 }
      ]),
    RESOURCE_REASON.InsufficientCapacity
  );
  assertCode(() => book.reservation('r1'), RESOURCE_REASON.InvalidReservation);
  assert.equal(book.available('launcher', 0, 10), 2);
});

test('预留 id 全局唯一', () => {
  const book = inventory(5);
  book.reserve({ id: 'r1', poolId: 'ammo', amount: 1 });
  assertCode(
    () => book.reserve({ id: 'r1', poolId: 'ammo', amount: 1 }),
    RESOURCE_REASON.DuplicateReservation
  );
});

test('容量型区间必须合法', () => {
  const book = capacity(2);
  assertCode(
    () => book.reserve({ id: 'r1', poolId: 'launcher', amount: 1, fromBTU: 10, untilBTU: 10 }),
    RESOURCE_REASON.InvalidInterval
  );
  assertCode(
    () => book.reserve({ id: 'r2', poolId: 'launcher', amount: 1, fromBTU: -1, untilBTU: 10 }),
    RESOURCE_REASON.InvalidInterval
  );
});

test('预留数量必须为正整数', () => {
  const book = inventory(5);
  for (const amount of [0, -1, 1.5, '2']) {
    assertCode(
      () => book.reserve({ id: `r-${amount}`, poolId: 'ammo', amount }),
      RESOURCE_REASON.InvalidReservation
    );
  }
});

test('非法状态转移被拒绝', () => {
  const book = inventory(5);
  book.reserve({ id: 'r1', poolId: 'ammo', amount: 1 });
  book.commit('r1');
  assertCode(() => book.commit('r1'), RESOURCE_REASON.InvalidState);
  book.reserve({ id: 'r2', poolId: 'ammo', amount: 1 });
  book.release('r2');
  assertCode(() => book.release('r2'), RESOURCE_REASON.InvalidState);
});

test('库存型可以即时 consume', () => {
  const book = inventory(5);
  book.consume({ id: 'c1', poolId: 'ammo', amount: 2, actionId: 'a1' });
  assert.equal(book.available('ammo'), 3);
  assert.equal(book.reservation('c1').state, RESERVATION_STATE.Committed);
  assertCode(() => book.consume({ id: 'c1', poolId: 'ammo', amount: 1 }), RESOURCE_REASON.DuplicateReservation);
});

test('瞬时型资源只能 consume，不能 reserve', () => {
  const book = new ResourceBook([
    createResourcePool({ id: 'burst', kind: POOL_KIND.Instant, capacity: 2 })
  ]);
  assertCode(
    () => book.reserve({ id: 'r1', poolId: 'burst', amount: 1 }),
    RESOURCE_REASON.InvalidPool
  );
  book.consume({ id: 'c1', poolId: 'burst', amount: 2 });
  assert.equal(book.available('burst'), 0);
  assertCode(
    () => book.consume({ id: 'c2', poolId: 'burst', amount: 1 }),
    RESOURCE_REASON.InsufficientCapacity
  );
});

test('流量型按 BTU 区间共享容量', () => {
  const book = new ResourceBook([
    createResourcePool({ id: 'coolant', kind: POOL_KIND.Flow, capacity: 3, unit: 'per-btu' })
  ]);
  book.reserve({ id: 'r1', poolId: 'coolant', amount: 2, fromBTU: 0, untilBTU: 5 });
  book.reserve({ id: 'r2', poolId: 'coolant', amount: 1, fromBTU: 0, untilBTU: 5 });
  assert.equal(book.available('coolant', 0, 5), 0);
  assert.equal(book.available('coolant', 5, 10), 3);
});

test('未知能力不能静默视为可用', () => {
  const profile = new CapabilityProfile({ shipId: 'A', provisions: [] });
  const result = profile.resolve('laser');
  assert.equal(result.status, CAPABILITY_STATUS.Unknown);
  assert.equal(result.available, false);
  assert.equal(result.reason, 'NO_PROVISION');
});

test('能力状态按 Available→Degraded→Restricted→Unavailable→Unknown 选择', () => {
  const profile = new CapabilityProfile({
    shipId: 'A',
    provisions: [
      createCapabilityProvision({ id: 'p1', capabilityId: 'laser', providerId: 'A', status: CAPABILITY_STATUS.Degraded }),
      createCapabilityProvision({ id: 'p2', capabilityId: 'laser', providerId: 'A2', status: CAPABILITY_STATUS.Available })
    ]
  });
  const result = profile.resolve('laser');
  assert.equal(result.status, CAPABILITY_STATUS.Available);
  assert.equal(result.available, true);
});

test('能力提供校验状态、容量与依赖数组', () => {
  assert.throws(
    () => createCapabilityProvision({ id: 'p', capabilityId: 'c', providerId: 'x', status: 'ready' }),
    /未知能力状态/
  );
  assert.throws(
    () => createCapabilityProvision({ id: 'p', capabilityId: 'c', providerId: 'x', capacity: 0 }),
    /capacity/
  );
  assert.throws(
    () => createCapabilityProvision({ id: 'p', capabilityId: 'c', providerId: 'x', dependsOn: [''] }),
    /dependsOn/
  );
});

test('能力快照不可变', () => {
  const profile = new CapabilityProfile({
    shipId: 'A',
    provisions: [createCapabilityProvision({ id: 'p1', capabilityId: 'laser', providerId: 'A' })]
  });
  const snap = profile.snapshot();
  assert.ok(Object.isFrozen(snap));
  assert.ok(Object.isFrozen(snap[0]));
  assert.ok(Object.isFrozen(snap[0].dependsOn));
  assert.throws(() => snap.push({}), /not extensible|object is not extensible/i);
});

test('资源快照包含池与预留且不可变', () => {
  const book = inventory(5);
  book.reserve({ id: 'r1', poolId: 'ammo', amount: 2 });
  const snap = book.snapshot();
  assert.ok(Object.isFrozen(snap));
  assert.ok(Object.isFrozen(snap.pools));
  assert.ok(Object.isFrozen(snap.reservations));
  assert.equal(snap.pools[0].available, 3);
  assert.equal(snap.reservations[0].amount, 2);
  assert.throws(() => snap.pools[0].available = 99, /read only|not extensible|Cannot assign/i);
});

let passed = 0;
for (const { name, fn } of tests) {
  try {
    fn();
    passed++;
    console.log(`✓ ${name}`);
  } catch (error) {
    failed++;
    console.error(`✗ ${name}`);
    console.error(error);
  }
}

console.log(`\n${passed} 通过 / ${failed} 失败`);
if (failed > 0) {
  process.exitCode = 1;
}
