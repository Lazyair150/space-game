import assert from 'node:assert/strict';
import {
  ACTION_STATE,
  PHASE_STATE,
  BattleAction,
  BattleActionError,
  BattleActionRegistry,
  createActionDefinition
} from '../src/battle/action.js';

const tests = [];
let failed = 0;

function test(name, fn) {
  tests.push({ name, fn });
}

function definition(overrides = {}) {
  return {
    id: 'A:move:1',
    ownerId: 'A',
    type: 'MOVE',
    phases: [
      { name: 'route-validation', payload: { target: 'B2' } },
      { name: 'traversal' },
      { name: 'arrival-commit' }
    ],
    ...overrides
  };
}

function executing() {
  const action = new BattleAction(createActionDefinition(definition()));
  action.lock().admit().begin();
  return action;
}

test('行动定义必须显式给出 id、owner、type 和非空阶段', () => {
  assert.throws(() => createActionDefinition({ id: '', ownerId: 'A', type: 'MOVE', phases: [{ name: 'x' }] }), /id/);
  assert.throws(() => createActionDefinition({ id: 'a', ownerId: '', type: 'MOVE', phases: [{ name: 'x' }] }), /ownerId/);
  assert.throws(() => createActionDefinition({ id: 'a', ownerId: 'A', type: '', phases: [{ name: 'x' }] }), /type/);
  assert.throws(() => createActionDefinition({ id: 'a', ownerId: 'A', type: 'MOVE', phases: [] }), /phases/);
  assert.throws(
    () => createActionDefinition(definition({ phases: [{ name: 'x' }, { name: 'x' }] })),
    /阶段重复/
  );
  assert.throws(
    () => createActionDefinition(definition({ phases: [{ name: '' }] })),
    /阶段 name/
  );
});

test('合法生命周期按 Planned→Locked→Admitted→Executing 推进', () => {
  const action = new BattleAction(createActionDefinition(definition()));
  assert.equal(action.state, ACTION_STATE.Planned);
  action.lock();
  assert.equal(action.state, ACTION_STATE.Locked);
  action.admit();
  assert.equal(action.state, ACTION_STATE.Admitted);
  action.begin();
  assert.equal(action.state, ACTION_STATE.Executing);
  assert.equal(action.phaseState(0), PHASE_STATE.Active);
});

test('不能跳级或重复执行状态转移', () => {
  const action = new BattleAction(createActionDefinition(definition()));
  assert.throws(() => action.admit(), error => error.code === 'INVALID_TRANSITION');
  assert.throws(() => action.begin(), error => error.code === 'INVALID_TRANSITION');
  action.lock();
  assert.throws(() => action.lock(), error => error.code === 'INVALID_TRANSITION');
  action.admit();
  assert.throws(() => action.admit(), error => error.code === 'INVALID_TRANSITION');
});

test('阶段完成与进入下一阶段严格分离', () => {
  const action = executing();
  assert.throws(() => action.nextPhase(), error => error.code === 'PHASE_NOT_COMPLETED');
  action.completePhase();
  assert.equal(action.phaseState(0), PHASE_STATE.Completed);
  assert.equal(action.phaseIndex, 0);
  action.nextPhase();
  assert.equal(action.phaseIndex, 1);
  assert.equal(action.phaseState(1), PHASE_STATE.Active);
});

test('全部阶段完成后才能 complete', () => {
  const action = executing();
  assert.throws(() => action.complete(), error => error.code === 'PHASES_INCOMPLETE');

  action.completePhase();
  action.nextPhase();
  action.completePhase();
  action.nextPhase();
  action.completePhase();
  assert.throws(() => action.nextPhase(), error => error.code === 'NO_MORE_PHASES');
  action.complete();
  assert.equal(action.state, ACTION_STATE.Completed);
  assert.equal(action.finished, true);
});

test('Planned 行动只能 Cancelled，不能 Interrupted/Failed', () => {
  const action = new BattleAction(createActionDefinition(definition()));
  assert.throws(() => action.interrupt('x'), error => error.code === 'INVALID_TRANSITION');
  assert.throws(() => action.fail('x'), error => error.code === 'INVALID_TRANSITION');
  action.cancel('计划撤销');
  assert.equal(action.state, ACTION_STATE.Cancelled);
  assert.equal(action.reason, '计划撤销');
});

test('Locked 行动可以取消；Admitted 之后不能免费取消', () => {
  const action = new BattleAction(createActionDefinition(definition()));
  action.lock();
  action.cancel('未开始');
  assert.equal(action.state, ACTION_STATE.Cancelled);

  const other = new BattleAction(createActionDefinition(definition({ id: 'other' })));
  other.lock().admit();
  assert.throws(() => other.cancel('too late'), error => error.code === 'ACTION_ALREADY_STARTED');
});

test('Executing 行动可以 Interrupted 或 Failed，并记录原因', () => {
  const interrupted = executing();
  interrupted.interrupt('组件被摧毁');
  assert.equal(interrupted.state, ACTION_STATE.Interrupted);
  assert.equal(interrupted.reason, '组件被摧毁');

  const failed = executing();
  failed.fail('路径无效');
  assert.equal(failed.state, ACTION_STATE.Failed);
  assert.equal(failed.reason, '路径无效');
});

test('终态不能再转移', () => {
  const action = executing();
  action.completePhase();
  action.nextPhase();
  action.completePhase();
  action.nextPhase();
  action.completePhase();
  action.complete();

  assert.throws(() => action.interrupt('x'), error => error.code === 'ACTION_FINISHED');
  assert.throws(() => action.fail('x'), error => error.code === 'ACTION_FINISHED');
  assert.throws(() => action.cancel('x'), error => error.code === 'ACTION_ALREADY_STARTED');
});

test('阶段完成但行动不会自动完成', () => {
  const action = executing();
  action.completePhase();
  action.nextPhase();
  action.completePhase();
  action.nextPhase();
  action.completePhase();
  assert.equal(action.state, ACTION_STATE.Executing);
  assert.equal(action.finished, false);
});

test('阶段事件描述稳定且可写入时间线', () => {
  const action = executing();
  const event = action.phaseEventDescriptor('started');
  assert.equal(event.type, 'ACTION_PHASE');
  assert.equal(event.actionId, 'A:move:1');
  assert.equal(event.phaseName, 'route-validation');
  assert.equal(event.stableKey, 'A:move:1:phase:0:started');
  assert.equal(event.event, 'started');
  assert.equal(Object.isFrozen(event), true);
  assert.throws(() => action.phaseEventDescriptor('bogus'), /started\/completed/);
});

test('阶段索引越界被拒绝', () => {
  const action = executing();
  assert.throws(() => action.phaseState(-1), error => error.code === 'INVALID_PHASE_INDEX');
  assert.throws(() => action.phaseState(3), error => error.code === 'INVALID_PHASE_INDEX');
});

test('定义中的 phase payload 被冻结，外部修改无效', () => {
  const payload = { target: 'B2' };
  const action = new BattleAction(
    createActionDefinition(definition({ phases: [{ name: 'route', payload }] }))
  );
  payload.target = 'Z9';
  action.lock().admit().begin();
  const event = action.phaseEventDescriptor('started');
  assert.equal(event.payload.target, 'B2');
  assert.equal(Object.isFrozen(event.payload), true);
});

test('快照是冻结副本，不暴露内部数组', () => {
  const action = executing();
  const snapshot = action.snapshot();
  assert.equal(snapshot.state, ACTION_STATE.Executing);
  assert.deepEqual(snapshot.phaseStates, ['Active', 'Pending', 'Pending']);
  assert.equal(Object.isFrozen(snapshot), true);
  assert.equal(Object.isFrozen(snapshot.phaseStates), true);
  assert.throws(() => snapshot.phaseStates.push('Completed'), TypeError);
});

test('注册表拒绝重复 id，未知 id 报错', () => {
  const registry = new BattleActionRegistry();
  registry.create(definition());
  assert.equal(registry.size, 1);
  assert.equal(registry.has('A:move:1'), true);
  assert.throws(() => registry.create(definition()), error => error.code === 'ACTION_DUPLICATE');
  assert.throws(() => registry.get('missing'), error => error.code === 'UNKNOWN_ACTION');
});

test('注册表快照包含每个行动的当前状态', () => {
  const registry = new BattleActionRegistry();
  const first = registry.create(definition());
  registry.create(definition({ id: 'B:fire:1', ownerId: 'B', type: 'FIRE' }));
  first.lock().admit().begin();

  const snapshot = registry.snapshot();
  assert.equal(snapshot.length, 2);
  assert.equal(snapshot[0].state, ACTION_STATE.Executing);
  assert.equal(snapshot[1].state, ACTION_STATE.Planned);
  assert.equal(Object.isFrozen(snapshot), true);
});

test('理由必须是非空字符串或省略', () => {
  const action = executing();
  assert.throws(() => action.interrupt(''), error => error.code === 'INVALID_REASON');
  assert.throws(() => action.fail(123), error => error.code === 'INVALID_REASON');
});

test('行动不拥有时间：没有 now/tick/schedule 方法', () => {
  const action = executing();
  assert.equal(Object.prototype.hasOwnProperty.call(action, 'now'), false);
  assert.equal(typeof action.tick, 'undefined');
  assert.equal(typeof action.schedule, 'undefined');
});

for (const { name, fn } of tests) {
  try {
    fn();
    console.log(`✓ ${name}`);
  } catch (error) {
    failed += 1;
    console.error(`✗ ${name}`);
    console.error(error);
  }
}

console.log(`\n${tests.length - failed} 通过 / ${failed} 失败`);
if (failed > 0) process.exitCode = 1;
