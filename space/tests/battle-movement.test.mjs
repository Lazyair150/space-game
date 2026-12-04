import assert from 'node:assert/strict';
import {
  findGridPath,
  MOVEMENT_REASON,
  MOVEMENT_STATE,
  MovementError,
  MovementPlan,
  createGrid,
  createRoute
} from '../src/battle/movement.js';
import { createTerrainBoard } from '../src/battle/terrain-domain.js';

const tests = [];
let failed = 0;

function test(name, fn) {
  tests.push({ name, fn });
}

function assertCode(fn, code) {
  assert.throws(fn, (error) => {
    assert.ok(error instanceof MovementError, `expected MovementError, got ${error}`);
    assert.equal(error.code, code);
    return true;
  });
}

function grid(blocked = []) {
  return createGrid({ id: 'arena', width: 5, height: 5, blocked });
}

function route(waypoints = [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }]) {
  return createRoute({ id: 'move-1', actorId: 'A', waypoints });
}

test('网格必须显式声明尺寸且阻挡格在界内', () => {
  assert.throws(() => createGrid({ id: '', width: 5, height: 5 }), /id/);
  assert.throws(() => createGrid({ id: 'g', width: 0, height: 5 }), /width/);
  assert.throws(() => createGrid({ id: 'g', width: 5, height: 5, blocked: [{ x: 5, y: 0 }] }), /网格内/);
  const g = grid([{ x: 3, y: 3 }]);
  assert.equal(g.isInside({ x: 0, y: 0 }), true);
  assert.equal(g.isInside({ x: 5, y: 0 }), false);
  assert.equal(g.isBlocked({ x: 3, y: 3 }), true);
  assert.equal(g.hasLineOfSight({ x: 0, y: 3 }, { x: 4, y: 3 }), false);
});

test('路线至少两个 waypoint 且必须正交相邻', () => {
  assert.throws(() => createRoute({ id: 'r', actorId: 'A', waypoints: [{ x: 0, y: 0 }] }), /至少/);
  assert.throws(
    () => createRoute({ id: 'r', actorId: 'A', waypoints: [{ x: 0, y: 0 }, { x: 1, y: 1 }] }),
    /正交相邻/
  );
  assert.throws(
    () => createRoute({ id: '', actorId: 'A', waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }] }),
    /id/
  );
});

test('路线不能包含界外或静态阻挡格', () => {
  assertCode(
    () => new MovementPlan({ route: route([{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }, { x: 3, y: 0 }, { x: 4, y: 0 }, { x: 5, y: 0 }]), grid: grid(), segmentBTU: 3 }),
    MOVEMENT_REASON.UnknownCell
  );
  assertCode(
    () => new MovementPlan({ route: route([{ x: 0, y: 0 }, { x: 1, y: 0 }]), grid: grid([{ x: 1, y: 0 }]), segmentBTU: 3 }),
    MOVEMENT_REASON.BlockedCell
  );
});

test('段结束 BTU 按显式 segmentBTU 与 startBTU 计算', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 3, startBTU: 10 });
  assert.equal(plan.segments.length, 2);
  assert.equal(plan.segments[0].startBTU, 10);
  assert.equal(plan.segments[0].endBTU, 13);
  assert.equal(plan.segments[1].endBTU, 16);
  assert.equal(plan.position.x, 0);
  assert.equal(plan.state, MOVEMENT_STATE.Ready);
});

test('到达段结束 BTU 之前提交被拒绝且位置不变', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 3 });
  assertCode(() => plan.attemptNext({ btu: 2 }), MOVEMENT_REASON.TooEarly);
  assert.equal(plan.position.x, 0);
  assert.equal(plan.committedSegments, 0);
});

test('到达段结束 BTU 后提交位置并推进到下一段', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 3 });
  plan.attemptNext({ btu: 3 });
  assert.equal(plan.position.x, 1);
  assert.equal(plan.committedSegments, 1);
  assert.equal(plan.state, MOVEMENT_STATE.Active);
  plan.attemptNext({ btu: 6 });
  assert.equal(plan.position.x, 2);
  assert.equal(plan.state, MOVEMENT_STATE.Completed);
  assert.equal(plan.committedSegments, 2);
});

test('已提交段不能回滚，完成后再提交报错', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 1 });
  plan.attemptNext({ btu: 1 });
  assert.equal(plan.position.x, 1);
  plan.attemptNext({ btu: 2 });
  assert.equal(plan.state, MOVEMENT_STATE.Completed);
  assertCode(() => plan.attemptNext({ btu: 3, blocked: true }), MOVEMENT_REASON.InvalidState);
  assert.equal(plan.position.x, 2);
});

test('目标被占用时进入 blocked，不提交位置', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 2 });
  const snapshot = plan.attemptNext({ btu: 2, occupied: true });
  assert.equal(snapshot.state, MOVEMENT_STATE.Blocked);
  assert.equal(snapshot.reason, MOVEMENT_REASON.OccupiedDestination);
  assert.equal(snapshot.position.x, 0);
  assert.equal(snapshot.committedSegments, 0);
});

test('解除占用后从当前段继续，不重复计算已提交段', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 2 });
  plan.attemptNext({ btu: 2, occupied: true });
  const resumed = plan.attemptNext({ btu: 2, occupied: false });
  assert.equal(resumed.state, MOVEMENT_STATE.Active);
  assert.equal(resumed.position.x, 1);
  assert.equal(resumed.committedSegments, 1);
});

test('动态阻挡与占用使用稳定的原因码', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 1 });
  const blocked = plan.attemptNext({ btu: 1, blocked: true });
  assert.equal(blocked.reason, MOVEMENT_REASON.BlockedCell);
  const occupied = plan.attemptNext({ btu: 1, occupied: true });
  assert.equal(occupied.reason, MOVEMENT_REASON.OccupiedDestination);
});

test('移动快照包含段与当前位置且不可变', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 1 });
  const snap = plan.snapshot();
  assert.ok(Object.isFrozen(snap));
  assert.ok(Object.isFrozen(snap.position));
  assert.ok(Object.isFrozen(snap.segments));
  assert.equal(snap.totalSegments, 2);
  assert.throws(() => snap.position.x = 99, /read only|not extensible|Cannot assign/i);
});

test('非法 btu 与非法状态被拒绝', () => {
  const plan = new MovementPlan({ route: route(), grid: grid(), segmentBTU: 1 });
  assertCode(() => plan.attemptNext({ btu: -1 }), MOVEMENT_REASON.InvalidRoute);
  plan.attemptNext({ btu: 1 });
  plan.attemptNext({ btu: 2 });
  assertCode(() => plan.attemptNext({ btu: 3 }), MOVEMENT_REASON.InvalidState);
});

test('没有路线时不能构造移动计划', () => {
  assert.throws(() => new MovementPlan({ grid: grid(), segmentBTU: 1 }), /有效路线/);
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


test('Movement Grid delegates movement and sight semantics to TerrainBoard', () => {
  const terrainBoard = createTerrainBoard({
    id: 'legacy-map',
    cells: [[{ kind: 'deck' }, { kind: 'crate' }, { kind: 'deck' }], [{ kind: 'coolant' }, { kind: 'wall' }, { kind: 'deck' }]],
  });
  const g = createGrid({ id: 'terrain-grid', width: 3, height: 2, terrainBoard });
  assert.equal(g.isBlocked({ x: 1, y: 0 }), true);
  assert.equal(g.blocksLineOfSight({ x: 1, y: 0 }), true);
  assert.equal(g.hasLineOfSight({ x: 0, y: 0 }, { x: 1, y: 0 }), true);
  assert.equal(g.hasLineOfSight({ x: 0, y: 0 }, { x: 2, y: 0 }), false);
  assert.equal(g.isBlocked({ x: 0, y: 1 }), false);
  assert.equal(g.terrainAt({ x: 0, y: 1 }).kind, 'coolant');
  assert.throws(() => createGrid({ id: 'wrong-size', width: 4, height: 2, terrainBoard }), /dimensions/);
});


test('grid pathfinding finds deterministic shortest routes around terrain and respects occupancy', () => {
  const terrainBoard = createTerrainBoard({
    id: 'path-board',
    cells: [
      [{ kind: 'deck' }, { kind: 'crate' }, { kind: 'deck' }],
      [{ kind: 'deck' }, { kind: 'deck' }, { kind: 'deck' }],
    ],
  });
  const g = createGrid({ id: 'path-grid', width: 3, height: 2, terrainBoard });
  const path = findGridPath(g, { x: 0, y: 0 }, { x: 2, y: 0 });
  assert.deepEqual(path, [
    { x: 0, y: 0 }, { x: 0, y: 1 }, { x: 1, y: 1 }, { x: 2, y: 1 }, { x: 2, y: 0 },
  ]);
  assert.equal(findGridPath(g, { x: 0, y: 0 }, { x: 2, y: 0 }, { maxSteps: 3 }), null);
  assert.equal(findGridPath(g, { x: 0, y: 0 }, { x: 2, y: 0 }, { occupied: [{ x: 1, y: 1 }] }), null);
  assert.equal(findGridPath(g, { x: 0, y: 0 }, { x: 1, y: 0 }), null);
});
