import assert from 'node:assert/strict';
import {
  BattlePulseDriver,
  createPulseConfig
} from '../src/battle/pulse.js';

const tests = [];
let failed = 0;

function test(name, fn) {
  tests.push({ name, fn });
}

function config(kMax = 2) {
  return createPulseConfig({
    roundLength: 20,
    pulseTimes: [1, 5, 10, 15],
    kMax
  });
}

function makeDriver({ kMax = 2, eligible = () => true, requestTick, kForRound } = {}) {
  const requests = [];
  const driver = new BattlePulseDriver(config(kMax), {
    ships: ['A', 'B'],
    isEligible: (shipId, context) => eligible(shipId, context),
    requestTick: request => {
      requests.push(request);
      return requestTick ? requestTick(request) : { status: 'accepted' };
    },
    kForRound
  });
  return { driver, requests };
}

function acceptAndCommit(driver, pulse, shipId = 'A') {
  const request = pulse.requests.find(item => item.shipId === shipId);
  assert.ok(request, `脉冲 ${pulse.btu} 应有 ${shipId} 的请求`);
  driver.commitInbox(request.requestId, { ok: true });
  return request;
}

test('脉冲配置必须显式给出回合长度、递增脉冲和 K 上限', () => {
  assert.throws(() => createPulseConfig({ roundLength: 0, pulseTimes: [1], kMax: 1 }), /roundLength/);
  assert.throws(() => createPulseConfig({ roundLength: 10, pulseTimes: [], kMax: 1 }), /pulseTimes/);
  assert.throws(() => createPulseConfig({ roundLength: 10, pulseTimes: [5, 5], kMax: 1 }), /严格递增/);
  assert.throws(() => createPulseConfig({ roundLength: 10, pulseTimes: [5, 4], kMax: 1 }), /严格递增/);
  assert.throws(() => createPulseConfig({ roundLength: 10, pulseTimes: [10], kMax: 1 }), /内的整数/);
  assert.throws(() => createPulseConfig({ roundLength: 10, pulseTimes: [1], kMax: -1 }), /kMax/);

  const value = config(3);
  assert.equal(value.roundLength, 20);
  assert.deepEqual([...value.pulseTimes], [1, 5, 10, 15]);
  assert.equal(value.kMax, 3);
});

test('K 小于脉冲数时采用前 K 次有资格的脉冲', () => {
  const { driver } = makeDriver({ kMax: 2, eligible: shipId => shipId === 'A' });

  const first = driver.runPulse();
  assert.equal(first.requests.length, 1);
  acceptAndCommit(driver, first, 'A');
  assert.equal(driver.kRemaining('A'), 1);

  const second = driver.runPulse();
  assert.equal(second.requests.length, 1);
  acceptAndCommit(driver, second, 'A');
  assert.equal(driver.kRemaining('A'), 0);

  const third = driver.runPulse();
  assert.equal(third.requests.length, 0);
});

test('无资格脉冲跳过且不消耗 K', () => {
  const { driver } = makeDriver({
    kMax: 2,
    eligible: (shipId, context) => shipId === 'A' && context.btu === 5
  });

  const first = driver.runPulse();
  assert.equal(first.requests.length, 0);
  assert.equal(driver.kRemaining('A'), 2);

  const second = driver.runPulse();
  assert.equal(second.requests.length, 1);
  assert.equal(driver.kRemaining('A'), 1);
  acceptAndCommit(driver, second, 'A');
});

test('K=0 时不发出任何 Tick 请求', () => {
  const { driver, requests } = makeDriver({ kMax: 0 });
  const pulse = driver.runPulse();
  assert.equal(pulse.requests.length, 0);
  assert.equal(requests.length, 0);
  assert.equal(driver.kRemaining('A'), 0);
});

test('Rejected 不扣 K，后续合格脉冲仍可使用额度', () => {
  let count = 0;
  const { driver } = makeDriver({
    kMax: 2,
    eligible: shipId => shipId === 'A',
    requestTick: () => (count++ === 0 ? { status: 'rejected' } : { status: 'accepted' })
  });

  const first = driver.runPulse();
  assert.equal(first.requests[0].status, 'rejected');
  assert.equal(driver.kRemaining('A'), 2);
  assert.equal(driver.pendingRequestIds.length, 0);

  const second = driver.runPulse();
  assert.equal(second.requests[0].status, 'accepted');
  assert.equal(driver.kRemaining('A'), 1);
  acceptAndCommit(driver, second);
});

test('Accepted 扣 K，结果未进入 Inbox 前不能推进脉冲', () => {
  const { driver } = makeDriver({
    kMax: 2,
    eligible: shipId => shipId === 'A'
  });
  const first = driver.runPulse();
  acceptAndCommit(driver, first, 'A');

  assert.equal(driver.kRemaining('A'), 1);
  assert.equal(driver.pendingRequestIds.length, 0);

  const second = driver.runPulse();
  const pending = second.requests.find(item => item.shipId === 'A');
  assert.ok(pending);
  assert.equal(driver.kRemaining('A'), 0);
  assert.deepEqual(driver.pendingRequestIds, [pending.requestId]);

  assert.throws(() => driver.runPulse(), error => error.code === 'PULSE_BARRIER');
  assert.equal(driver.currentBTU, 10);

  driver.commitInbox(pending.requestId, { ok: true });
  assert.equal(driver.pendingRequestIds.length, 0);
  assert.ok(driver.inbox.some(item => item.requestId === pending.requestId));
  assert.equal(driver.currentBTU, 10);
});

test('Unknown 不当作拒绝；对账 Accepted 后按原 RequestId 扣 K 且不重复请求', () => {
  let calls = 0;
  const { driver } = makeDriver({
    kMax: 1,
    eligible: shipId => shipId === 'A',
    requestTick: () => {
      calls += 1;
      return { status: 'unknown' };
    }
  });

  const first = driver.runPulse();
  const request = first.requests[0];
  assert.equal(request.status, 'unknown');
  assert.equal(driver.kRemaining('A'), 1);
  assert.equal(driver.unknownRequestIds.length, 1);
  assert.throws(() => driver.runPulse(), error => error.code === 'PULSE_BARRIER');

  driver.resolveRequest(request.requestId, 'accepted');
  assert.equal(calls, 1);
  assert.equal(driver.kRemaining('A'), 0);
  assert.equal(driver.pendingRequestIds.length, 1);
  assert.throws(
    () => driver.resolveRequest(request.requestId, 'rejected'),
    error => error.code === 'REQUEST_ALREADY_RESOLVED'
  );

  driver.commitInbox(request.requestId, { recovered: true });
  assert.equal(driver.pendingRequestIds.length, 0);
});

test('Unknown Tick exposes an immutable request snapshot for explicit reconciliation', () => {
  const { driver } = makeDriver({
    kMax: 1,
    eligible: shipId => shipId === 'A',
    requestTick: () => ({
      status: 'unknown',
      payload: { reason: 'response-lost', evidence: { transportAttempt: 1 } },
    }),
  });
  const pulse = driver.runPulse();
  const original = pulse.requests[0];
  const snapshot = driver.getRequest(original.requestId);

  assert.ok(snapshot);
  assert.notStrictEqual(snapshot, original);
  assert.deepEqual(snapshot, original);
  assert.equal(Object.isFrozen(snapshot), true);
  assert.equal(Object.isFrozen(snapshot.payload), true);
  assert.equal(Object.isFrozen(snapshot.payload.evidence), true);
  assert.throws(() => {
    snapshot.payload.evidence.transportAttempt = 2;
  }, TypeError);
  assert.equal(driver.getRequest('missing-request'), undefined);
  assert.deepEqual(driver.unknownRequestIds, [original.requestId]);
});


test('Unknown 对账为 Rejected 时不扣 K 且解除屏障', () => {
  const { driver } = makeDriver({
    kMax: 1,
    eligible: shipId => shipId === 'A',
    requestTick: () => ({ status: 'unknown' })
  });
  const first = driver.runPulse();
  const request = first.requests[0];

  driver.resolveRequest(request.requestId, 'rejected');
  assert.equal(driver.kRemaining('A'), 1);
  assert.equal(driver.unknownRequestIds.length, 0);
  assert.doesNotThrow(() => driver.runPulse());
});

test('脉冲请求 ID 稳定且与飞船/时刻绑定', () => {
  const { driver } = makeDriver({ kMax: 1 });
  const first = driver.runPulse();
  assert.equal(first.requests[0].requestId, 'pulse:1:A');
  assert.equal(first.requests[1].requestId, 'pulse:1:B');
  acceptAndCommit(driver, first, 'A');
  acceptAndCommit(driver, first, 'B');
});

test('每回合重新锁定 K，上一回合剩余额度不结转', () => {
  const { driver } = makeDriver({
    kMax: 2,
    eligible: (shipId, context) => shipId === 'A' && context.btu < 20
  });

  const lengths = [];
  for (let i = 0; i < 4; i += 1) {
    const pulse = driver.runPulse();
    lengths.push(pulse.requests.length);
    if (pulse.requests.length > 0) acceptAndCommit(driver, pulse, 'A');
  }
  assert.deepEqual(lengths, [1, 1, 0, 0]);

  driver.runPulse();
  const nextRound = driver.runPulse();
  assert.equal(nextRound.roundIndex, 1);
  assert.equal(nextRound.requests.length, 0);
  assert.equal(driver.kRemaining('A'), 2);
});

test('kForRound 可以按回合显式变化', () => {
  const { driver } = makeDriver({
    kMax: 2,
    eligible: shipId => shipId === 'A',
    kForRound: (shipId, roundIndex) => (roundIndex === 0 ? 2 : 0)
  });

  assert.equal(driver.kRemaining('A'), 2);
  for (let i = 0; i < 4; i += 1) {
    const pulse = driver.runPulse();
    if (i < 2) {
      assert.equal(pulse.requests.length, 1);
      acceptAndCommit(driver, pulse, 'A');
    }
  }
  driver.runPulse();
  assert.equal(driver.roundIndex, 1);
  assert.equal(driver.kRemaining('A'), 0);
});

test('Inbox 重复写入被拒绝', () => {
  const { driver } = makeDriver({ kMax: 1, eligible: shipId => shipId === 'A' });
  const pulse = driver.runPulse();
  const request = acceptAndCommit(driver, pulse, 'A');
  assert.throws(
    () => driver.commitInbox(request.requestId, { ok: true }),
    error => error.code === 'INBOX_DUPLICATE'
  );
});

test('快照是副本且不暴露可变容器', () => {
  const { driver } = makeDriver({ kMax: 1, eligible: shipId => shipId === 'A' });
  const pulse = driver.runPulse();
  const request = pulse.requests[0];
  driver.commitInbox(request.requestId, { ok: true });

  const snapshot = driver.snapshot();
  assert.equal(snapshot.btu, 5);
  assert.equal(Object.isFrozen(snapshot), true);
  assert.equal(Object.isFrozen(snapshot.inbox), true);
  assert.throws(() => snapshot.inbox.push({}), TypeError);
});

test('关闭后拒绝继续运行脉冲', () => {
  const { driver } = makeDriver({ kMax: 1 });
  driver.close();
  assert.throws(() => driver.runPulse(), error => error.code === 'BATTLE_CLOSED');
});

test('非法请求状态被拒绝且不产生请求', () => {
  const { driver } = makeDriver({
    kMax: 1,
    eligible: shipId => shipId === 'A',
    requestTick: () => ({ status: 'maybe' })
  });
  assert.throws(
    () => driver.runPulse(),
    error => error.code === 'INVALID_REQUEST_RESULT'
  );
});

test('eligibility 回调返回非布尔值被拒绝', () => {
  const driver = new BattlePulseDriver(config(1), {
    ships: ['A'],
    isEligible: () => 1,
    requestTick: () => ({ status: 'accepted' })
  });
  assert.throws(
    () => driver.runPulse(),
    error => error.code === 'INVALID_ELIGIBILITY'
  );
});

test('batch 结果在返回后不可修改', () => {
  const { driver } = makeDriver({ kMax: 1, eligible: shipId => shipId === 'A' });
  const pulse = driver.runPulse();
  assert.equal(Object.isFrozen(pulse), true);
  assert.equal(Object.isFrozen(pulse.requests), true);
  assert.equal(Object.isFrozen(pulse.eligibility), true);
  assert.throws(() => {
    pulse.requests[0].status = 'rejected';
  }, TypeError);
});


test('Unknown 再次对账为 Unknown 时仍保持屏障', () => {
  const { driver } = makeDriver({
    kMax: 1,
    requestTick: () => ({ status: 'unknown' })
  });
  const pulse = driver.runPulse();
  const request = pulse.requests[0];
  driver.resolveRequest(request.requestId, 'unknown');
  assert.equal(driver.unknownRequestIds.length, 2);
  assert.throws(() => driver.runPulse(), error => error.code === 'PULSE_BARRIER');
});

test('最后一脉冲提交完成前不进入下一回合', () => {
  const { driver } = makeDriver({ kMax: 4, eligible: shipId => shipId === 'A' });
  for (let i = 0; i < 4; i += 1) {
    const pulse = driver.runPulse();
    if (pulse.requests.length > 0) acceptAndCommit(driver, pulse, 'A');
  }
  assert.equal(driver.roundIndex, 0);
  assert.equal(driver.snapshot().awaitingRoundAdvance, true);
  const next = driver.runPulse();
  assert.equal(next.roundIndex, 1);
  assert.equal(next.btu, 21);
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
