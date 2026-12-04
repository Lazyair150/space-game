import assert from 'node:assert/strict';
import {
  BattleTimeline,
  BattleTimelineError,
  createBattleConfig,
  createScheduledEvent
} from '../src/battle/timeline.js';

const tests = [];
let failed = 0;

function test(name, fn) {
  tests.push({ name, fn });
}

function event(id, btu, phase, overrides = {}) {
  return {
    id,
    btu,
    phase,
    type: 'test',
    stableKey: id,
    ...overrides
  };
}

const config = createBattleConfig({
  roundLength: 10,
  causalPhases: ['move', 'pre-effect', 'effect', 'post-effect']
});

test('配置必须显式给出正整数回合长度和非空因果阶段', () => {
  assert.throws(() => createBattleConfig({ roundLength: 0, causalPhases: ['a'] }), /roundLength/);
  assert.throws(() => createBattleConfig({ roundLength: 10, causalPhases: [] }), /causalPhases/);
  assert.throws(() => createBattleConfig({ roundLength: 10, causalPhases: ['a', 'a'] }), /重复/);
  assert.equal(config.roundLength, 10);
  assert.deepEqual([...config.causalPhases], ['move', 'pre-effect', 'effect', 'post-effect']);
});

test('同一事件集合的调度顺序不影响批次顺序', () => {
  const left = new BattleTimeline(config);
  const right = new BattleTimeline(config);

  left.scheduleBatch([
    event('c', 5, 'effect', { stableKey: 'c' }),
    event('a', 5, 'effect', { stableKey: 'a' }),
    event('b', 5, 'effect', { stableKey: 'b' })
  ]);
  right.scheduleBatch([
    event('b', 5, 'effect', { stableKey: 'b' }),
    event('c', 5, 'effect', { stableKey: 'c' }),
    event('a', 5, 'effect', { stableKey: 'a' })
  ]);

  const leftBatch = left.nextBatch();
  const rightBatch = right.nextBatch();
  assert.deepEqual(leftBatch.events.map(item => item.id), ['a', 'b', 'c']);
  assert.deepEqual(rightBatch.events.map(item => item.id), ['a', 'b', 'c']);
});

test('同一 BTU 按因果阶段顺序拆分为多个批次', () => {
  const timeline = new BattleTimeline(config);
  timeline.scheduleBatch([
    event('effect-1', 5, 'effect'),
    event('move-1', 5, 'move'),
    event('pre-1', 5, 'pre-effect')
  ]);

  assert.equal(timeline.nextBatch().phase, 'move');
  assert.equal(timeline.nextBatch().phase, 'pre-effect');
  assert.equal(timeline.nextBatch().phase, 'effect');
  assert.equal(timeline.nextBatch(), null);
});

test('同一 BTU 的不同阶段不会混进同一批次', () => {
  const timeline = new BattleTimeline(config);
  timeline.scheduleBatch([
    event('move-1', 5, 'move'),
    event('effect-1', 5, 'effect')
  ]);

  const move = timeline.nextBatch();
  assert.equal(move.events.length, 1);
  assert.equal(move.batchId, '5:move');

  const effect = timeline.nextBatch();
  assert.equal(effect.events.length, 1);
  assert.equal(effect.batchId, '5:effect');
});

test('跨过回合边界时会标记 roundBoundary', () => {
  const timeline = new BattleTimeline(config);
  timeline.scheduleBatch([
    event('inside-round', 5, 'move'),
    event('next-round', 10, 'move')
  ]);

  const first = timeline.nextBatch();
  assert.equal(first.roundIndex, 0);
  assert.equal(first.roundBoundary, false);
  assert.equal(timeline.roundStartBTU, 0);
  assert.equal(timeline.roundEndBTU, 10);

  const second = timeline.nextBatch();
  assert.equal(second.roundIndex, 1);
  assert.equal(second.roundBoundary, true);
  assert.equal(second.btu, 10);
});

test('payload 在调度时被复制并冻结，后续修改不影响已调度事件', () => {
  const payload = { target: 'A', amount: 3 };
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('one', 1, 'effect', { payload }));

  payload.amount = 99;
  const batch = timeline.nextBatch();
  assert.equal(batch.events[0].payload.amount, 3);
  assert.equal(Object.isFrozen(batch.events[0].payload), true);
  assert.throws(() => {
    batch.events[0].payload.amount = 1;
  }, TypeError);
});

test('重复事件 id 被拒绝且零副作用', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('one', 1, 'effect'));
  assert.throws(() => timeline.schedule(event('one', 2, 'effect')), /事件 id 重复/);
  assert.equal(timeline.pendingCount, 1);
});

test('待处理 stableKey 重复被拒绝', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('one', 1, 'effect', { stableKey: 'same' }));
  assert.throws(
    () => timeline.schedule(event('two', 1, 'effect', { stableKey: 'same' })),
    /stableKey 重复/
  );
});

test('批量调度是原子的：任一事件非法则整批不进入队列', () => {
  const timeline = new BattleTimeline(config);
  assert.throws(() => timeline.scheduleBatch([
    event('good', 1, 'effect'),
    event('bad', 1, 'unknown-phase')
  ]), /未知因果阶段/);

  assert.equal(timeline.pendingCount, 0);

  timeline.schedule(event('good', 1, 'effect'));
  assert.equal(timeline.pendingCount, 1);
});

test('不能把事件调度到已经越过的 BTU', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('later', 10, 'move'));
  timeline.nextBatch();

  assert.throws(() => timeline.schedule(event('past', 5, 'move')), /早于当前 BTU/);
});

test('nextBatch 只消费一个批次，peek 不消费', () => {
  const timeline = new BattleTimeline(config);
  timeline.scheduleBatch([
    event('move-1', 5, 'move'),
    event('effect-1', 5, 'effect')
  ]);

  const peeked = timeline.peek();
  assert.equal(peeked.id, 'move-1');
  assert.equal(timeline.pendingCount, 2);

  const batch = timeline.nextBatch();
  assert.equal(batch.events[0].id, 'move-1');
  assert.equal(timeline.pendingCount, 1);
});

test('关闭终局屏障后拒绝新事件，但已接受事件仍可 drain', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('accepted', 1, 'effect'));
  timeline.close();

  assert.equal(timeline.closed, true);
  assert.throws(() => timeline.schedule(event('new', 2, 'effect')), /终局屏障已关闭/);

  const batch = timeline.nextBatch();
  assert.equal(batch.events[0].id, 'accepted');
  assert.equal(timeline.nextBatch(), null);
});

test('快照是容器副本，不暴露内部事件数组', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('one', 1, 'effect'));

  const snapshot = timeline.snapshot();
  assert.equal(snapshot.currentBTU, 0);
  assert.equal(snapshot.events.length, 1);
  assert.throws(() => {
    snapshot.events.push({ id: 'fake' });
  }, TypeError);
});

test('事件 id 不能跨已消费批次重复使用', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('one', 1, 'effect'));
  timeline.nextBatch();

  assert.throws(() => timeline.schedule(event('one', 2, 'effect')), /事件 id 重复/);
});

test('未知阶段在单事件调度时也失败', () => {
  const timeline = new BattleTimeline(config);
  assert.throws(() => timeline.schedule(event('one', 1, 'nope')), /未知因果阶段/);
});

test('事件工厂拒绝负数 BTU 和空 id', () => {
  assert.throws(() => createScheduledEvent(event('', 1, 'effect')), /非空字符串/);
  assert.throws(() => createScheduledEvent(event('one', -1, 'effect')), /非负整数/);
});


test('同一 BTU 已提交的因果阶段不能倒退', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('move-1', 1, 'move'));
  timeline.nextBatch();
  timeline.schedule(event('effect-1', 1, 'effect'));
  timeline.nextBatch();
  assert.throws(
    () => timeline.schedule(event('late-move', 1, 'move')),
    (error) => error instanceof BattleTimelineError && error.code === 'PHASE_IN_PAST',
  );
});

test('runNextBatch 处理器失败时批次保留，可重试提交', () => {
  const timeline = new BattleTimeline(config);
  timeline.schedule(event('one', 1, 'move'));
  assert.throws(() => timeline.runNextBatch(() => { throw new Error('boom'); }), /boom/);
  assert.equal(timeline.pendingCount, 1);
  const batch = timeline.runNextBatch(() => {});
  assert.equal(batch.events.length, 1);
  assert.equal(timeline.pendingCount, 0);
});

for (const item of tests) {
  try {
    await item.fn();
    console.log(`✓ ${item.name}`);
  } catch (error) {
    failed += 1;
    console.error(`✗ ${item.name}`);
    console.error(error);
  }
}

console.log(`\n${tests.length - failed} 通过 / ${failed} 失败`);
if (failed > 0) process.exit(1);
