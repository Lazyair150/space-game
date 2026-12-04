import assert from 'node:assert/strict';
import test from 'node:test';
import {
  V3_ADAPTER_REASON,
  V3_REQUEST_KIND,
  V3_REQUEST_STATE,
  V3AdapterError,
  createV3Adapter,
  createV3HttpTransport,
  createV3WorldPulsePort,
} from '../src/battle/v3-adapter.js';

const assertCode = (fn, code) => {
  assert.throws(fn, (error) => error instanceof V3AdapterError && error.code === code);
};
const assertAsyncCode = async (fn, code) => {
  await assert.rejects(fn, (error) => error instanceof V3AdapterError && error.code === code);
};

function fakeTransport(handler) {
  const calls = [];
  return {
    calls,
    async submit(request) {
      calls.push(request);
      return handler(request);
    },
    async reconcile(ids) {
      return ids.map((requestId) => ({ requestId, status: 'unknown', error: 'NO_RESULT' }));
    },
  };
}

test('accepted 请求进入 accepted 并保留 orderRef', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted', orderRef: 'v3-order-1' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  const request = await adapter.submit({
    requestId: 'r1',
    kind: V3_REQUEST_KIND.ORDER_CREATE,
    payload: { config: { type: 'A', demand: [] } },
  });
  assert.equal(request.state, V3_REQUEST_STATE.ACCEPTED);
  assert.equal(request.orderRef, 'v3-order-1');
  assert.equal(transport.calls.length, 1);
});

test('rejected 请求保留原因且不生成 Inbox 结果', async () => {
  const transport = fakeTransport(async () => ({ status: 'rejected', reason: 'INVALID_ORDER' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  const request = await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.ORDER_CREATE });
  assert.equal(request.state, V3_REQUEST_STATE.REJECTED);
  assert.match(request.error, /INVALID_ORDER/);
  assert.equal(adapter.listResults().length, 0);
});

test('传输异常进入 unknown，不伪造 accepted', async () => {
  const transport = fakeTransport(async () => {
    throw new Error('network down');
  });
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  const request = await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.BATTLE_TICK });
  assert.equal(request.state, V3_REQUEST_STATE.UNKNOWN);
  assert.match(request.error, /network down/);
});

test('未完成/状态未知的 Tick 阻止新 RequestId，避免盲目重复推进 V3', async () => {
  const transport = fakeTransport(async () => {
    throw new Error('response lost after request may have committed');
  });
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  const first = await adapter.submit({
    requestId: 'tick-1',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { worldId: 'world:A' },
  });
  assert.equal(first.state, V3_REQUEST_STATE.UNKNOWN);
  await assertAsyncCode(
    () => adapter.submit({
      requestId: 'tick-2',
      kind: V3_REQUEST_KIND.BATTLE_TICK,
      payload: { worldId: 'world:B' },
    }),
    V3_ADAPTER_REASON.unknownRequest,
  );
  assert.equal(transport.calls.length, 1);
  assert.equal((await adapter.submit({
    requestId: 'tick-1',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { worldId: 'world:A' },
  })).state, V3_REQUEST_STATE.UNKNOWN);
  assert.equal(transport.calls.length, 1);
});

test('多 World Host 允许不同 World 独立推进 Tick，但同一 World 仍受 Inbox 屏障约束', async () => {
  const transport = fakeTransport(async (request) => ({
    status: 'accepted',
    body: { worldId: request.payload.worldId, worldVersion: 1 },
  }));
  transport.capabilities = { multiWorld: true };
  const adapter = createV3Adapter({ battleId: 'multi-world', transport });

  const alpha = await adapter.submit({
    requestId: 'tick:alpha:1',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { worldId: 'world:alpha' },
  });
  assert.equal(alpha.state, V3_REQUEST_STATE.ACCEPTED);

  const beta = await adapter.submit({
    requestId: 'tick:beta:1',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { worldId: 'world:beta' },
  });
  assert.equal(beta.state, V3_REQUEST_STATE.ACCEPTED);
  assert.equal(transport.calls.length, 2);

  await assertAsyncCode(
    () => adapter.submit({
      requestId: 'tick:alpha:2',
      kind: V3_REQUEST_KIND.BATTLE_TICK,
      payload: { worldId: 'world:alpha' },
    }),
    V3_ADAPTER_REASON.unknownRequest,
  );
  assert.equal(transport.calls.length, 2);

  adapter.ingest({ requestId: 'tick:alpha:1', resultId: 'result:alpha:1', payload: { worldVersion: 2 } });
  adapter.commitInbox('result:alpha:1');
  const nextAlpha = await adapter.submit({
    requestId: 'tick:alpha:2',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { worldId: 'world:alpha' },
  });
  assert.equal(nextAlpha.state, V3_REQUEST_STATE.ACCEPTED);
  assert.equal(transport.calls.length, 3);
});

test('Tick 只有在结果提交到 Inbox 后才允许创建下一请求', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'tick-1', kind: V3_REQUEST_KIND.BATTLE_TICK });
  await assertAsyncCode(
    () => adapter.submit({ requestId: 'tick-2', kind: V3_REQUEST_KIND.BATTLE_TICK }),
    V3_ADAPTER_REASON.unknownRequest,
  );
  adapter.ingest({ requestId: 'tick-1', resultId: 'result-1', payload: { worldVersion: 2 } });
  adapter.commitInbox('result-1');
  const next = await adapter.submit({ requestId: 'tick-2', kind: V3_REQUEST_KIND.BATTLE_TICK });
  assert.equal(next.state, V3_REQUEST_STATE.ACCEPTED);
  assert.equal(transport.calls.length, 2);
});

test('重复 submit 同一 RequestId 不二次调用 transport', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.BATTLE_TICK });
  const again = await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.BATTLE_TICK });
  assert.equal(again.state, V3_REQUEST_STATE.ACCEPTED);
  assert.equal(transport.calls.length, 1);
});

test('同一 RequestId 不能被复用于不同 World 或不同 payload', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted', body: { ok: true } }));
  const adapter = createV3Adapter({ battleId: 'request-fingerprint', transport });
  await adapter.submit({
    requestId: 'tick:stable',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { worldId: 'world:A', btu: 5 },
  });

  const reorderedEquivalent = await adapter.submit({
    requestId: 'tick:stable',
    kind: V3_REQUEST_KIND.BATTLE_TICK,
    payload: { btu: 5, worldId: 'world:A' },
  });
  assert.equal(reorderedEquivalent.state, V3_REQUEST_STATE.ACCEPTED);
  await assertAsyncCode(
    () => adapter.submit({
      requestId: 'tick:stable',
      kind: V3_REQUEST_KIND.BATTLE_TICK,
      payload: { worldId: 'world:B', btu: 5 },
    }),
    V3_ADAPTER_REASON.duplicateRequest,
  );
  assert.equal(transport.calls.length, 1);
});

test('重复 ResultId 被拒绝，避免重复结算', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.ORDER_SELECT });
  adapter.ingest({ requestId: 'r1', resultId: 'res1', payload: { hit: true } });
  assertCode(
    () => adapter.ingest({ requestId: 'r1', resultId: 'res1', payload: { hit: false } }),
    V3_ADAPTER_REASON.duplicateResult,
  );
});

test('未 Accepted 的请求不能接收结果', async () => {
  const transport = fakeTransport(async () => ({ status: 'rejected', reason: 'NO' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.ORDER_CREATE });
  assertCode(
    () => adapter.ingest({ requestId: 'r1', resultId: 'res1' }),
    V3_ADAPTER_REASON.invalidRequestState,
  );
});

test('Inbox 结果只能提交一次', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.ORDER_SELECT });
  adapter.ingest({ requestId: 'r1', resultId: 'res1' });
  assert.equal(adapter.commitInbox('res1').inboxCommitted, true);
  assertCode(() => adapter.commitInbox('res1'), V3_ADAPTER_REASON.resultAlreadyCommitted);
});

test('reconcile 用同一 RequestId 对账，不创建新请求', async () => {
  const transport = fakeTransport(async () => ({ status: 'unknown' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.ORDER_CREATE });
  await adapter.reconcile();
  assert.equal(transport.calls.length, 1);
  assert.equal(adapter.getRequest('r1').state, V3_REQUEST_STATE.UNKNOWN);
});

test('快照不可变且不暴露可写内部集合', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted' }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  await adapter.submit({ requestId: 'r1', kind: V3_REQUEST_KIND.ORDER_SELECT });
  const snapshot = adapter.snapshot();
  assert.equal(Object.isFrozen(snapshot), true);
  assert.equal(Object.isFrozen(snapshot.requests), true);
  assert.throws(() => snapshot.requests.push({}), TypeError);
});

test('HTTP transport 把订单提交映射到 /api/orders，并把 400 映射为 rejected', async () => {
  const seen = [];
  const fetchImpl = async (url, init) => {
    seen.push({ url, init });
    return new Response(JSON.stringify({ error: '订单非法' }), { status: 400 });
  };
  const transport = createV3HttpTransport({ baseUrl: 'http://127.0.0.1:5080/', fetchImpl });
  const result = await transport.submit({
    kind: V3_REQUEST_KIND.ORDER_CREATE,
    payload: { config: { type: 'A', demand: [{ shape: '圆', liquid: '空', count: 1 }] } },
  });
  assert.equal(result.status, 'rejected');
  assert.equal(result.reason, '订单非法');
  assert.equal(seen[0].url, 'http://127.0.0.1:5080/api/orders');
  assert.equal(JSON.parse(seen[0].init.body).type, 'A');
});

test('HTTP transport 拒绝非法 select index', async () => {
  const transport = createV3HttpTransport({
    baseUrl: 'http://127.0.0.1:5080',
    fetchImpl: async () => new Response('{}', { status: 200 }),
  });
  await assert.rejects(
    () => transport.submit({ kind: V3_REQUEST_KIND.ORDER_SELECT, payload: { index: -1 } }),
    /非负整数/,
  );
});

test('accepted 请求保存响应正文', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted', body: { orders: [1, 2] } }));
  const adapter = createV3Adapter({ battleId: 'b1', transport });
  const request = await adapter.submit({ requestId: 'r-body', kind: V3_REQUEST_KIND.STATE_READ });
  assert.deepEqual(request.body, { orders: [1, 2] });
});

test('HTTP transport 把 RequestId 放进请求头', async () => {
  const calls = [];
  const transport = createV3HttpTransport({
    baseUrl: 'http://example.test',
    fetchImpl: async (url, init) => {
      calls.push({ url, init });
      return new Response(JSON.stringify({ ok: true }), { status: 200, headers: { 'Content-Type': 'application/json' } });
    },
  });
  await transport.submit({ requestId: 'req-1', kind: V3_REQUEST_KIND.STATE_READ });
  assert.equal(calls[0].init.headers['X-Request-Id'], 'req-1');
});


test('singleton V3 Web demo transport is explicitly not a compatible Space World host', () => {
  const transport = createV3HttpTransport({
    baseUrl: 'http://127.0.0.1:5180',
    fetchImpl: async () => ({ ok: true, status: 200, text: async () => '{}' }),
  });
  const adapter = createV3Adapter({ battleId: 'space', transport });
  assert.equal(adapter.capabilities.multiWorld, false);
  assert.equal(adapter.capabilities.durableRequestIdempotency, false);
  assert.throws(
    () => createV3WorldPulsePort(adapter, { worldIdForShip: (shipId) => `world:${shipId}` }),
    (error) => error instanceof V3AdapterError
      && error.code === V3_ADAPTER_REASON.unsupportedHostContract,
  );
});

test('compatible per-World host commits the same Tick result to adapter Inbox', async () => {
  const transport = fakeTransport(async (request) => ({
    status: 'accepted',
    body: {
      worldId: request.payload.worldId,
      worldVersion: 7,
      readyOrders: [{ orderRef: 'order:arc', executionId: 'exec:7', state: 'Ready' }],
    },
  }));
  transport.capabilities = {
    multiWorld: true,
    durableRequestIdempotency: true,
    requestReconciliation: true,
    persistentInbox: true,
    worldCheckpoint: true,
  };
  const adapter = createV3Adapter({ battleId: 'space-battle', transport });
  const port = createV3WorldPulsePort(adapter, {
    worldIdForShip: (shipId) => `world:${shipId}`,
    isEligible: () => true,
  });
  const request = {
    requestId: 'tick:A:1', shipId: 'A', btu: 1,
    pulseId: 'pulse:1', roundIndex: 0, pulseIndex: 0,
  };
  assert.equal(port.submit(request).status, 'unknown');
  await port.resolve(request);
  const decision = port.submit(request);
  assert.equal(decision.status, 'accepted');
  assert.equal(decision.payload.worldVersion, 7);
  assert.equal(decision.payload.readyOrders[0].orderRef, 'order:arc');
  assert.equal(transport.calls.length, 1);
  assert.equal(transport.calls[0].payload.worldId, 'world:A');
  assert.equal(transport.calls[0].kind, V3_REQUEST_KIND.BATTLE_TICK);
  assert.equal(adapter.listResults()[0].inboxCommitted, true);
});

test('a ship cannot change its bound World during one Battle session', async () => {
  const transport = fakeTransport(async () => ({ status: 'accepted', body: {} }));
  transport.capabilities = {
    multiWorld: true,
    durableRequestIdempotency: true,
    requestReconciliation: true,
    persistentInbox: true,
    worldCheckpoint: true,
  };
  let boundWorld = 'world:A';
  const adapter = createV3Adapter({ battleId: 'stable-world-binding', transport });
  const port = createV3WorldPulsePort(adapter, {
    worldIdForShip: () => boundWorld,
    isEligible: () => true,
  });
  assert.equal(port.isEligible('A'), true);
  boundWorld = 'world:B';
  await assertAsyncCode(
    () => port.resolve({
      requestId: 'tick:binding-change',
      shipId: 'A',
      btu: 5,
      pulseId: 'pulse:5',
      roundIndex: 0,
      pulseIndex: 1,
    }),
    V3_ADAPTER_REASON.worldBindingChanged,
  );
  assert.equal(transport.calls.length, 0);
});

test('a Tick result for the wrong World remains Unknown and is not committed', async () => {
  const transport = fakeTransport(async () => ({
    status: 'accepted',
    body: { worldId: 'world:other', worldVersion: 3, readyOrders: [] },
  }));
  transport.capabilities = {
    multiWorld: true,
    durableRequestIdempotency: true,
    requestReconciliation: true,
    persistentInbox: true,
    worldCheckpoint: true,
  };
  const adapter = createV3Adapter({ battleId: 'wrong-world-result', transport });
  const port = createV3WorldPulsePort(adapter, { worldIdForShip: () => 'world:expected' });
  const request = {
    requestId: 'tick:wrong-world',
    shipId: 'A',
    btu: 5,
    pulseId: 'pulse:5',
    roundIndex: 0,
    pulseIndex: 1,
  };

  await port.resolve(request);
  const decision = port.submit(request);
  assert.equal(decision.status, 'unknown');
  assert.equal(decision.payload.reason, 'WORLD_CHECKPOINT_IDENTITY_MISMATCH');
  assert.equal(adapter.listResults().length, 0);
  assert.equal(adapter.getRequest(request.requestId).state, V3_REQUEST_STATE.ACCEPTED);
});

test('a Tick result without a valid World checkpoint version remains Unknown', async () => {
  const transport = fakeTransport(async () => ({
    status: 'accepted',
    body: { worldId: 'world:A', worldVersion: '4', readyOrders: [] },
  }));
  transport.capabilities = {
    multiWorld: true,
    durableRequestIdempotency: true,
    requestReconciliation: true,
    persistentInbox: true,
    worldCheckpoint: true,
  };
  const adapter = createV3Adapter({ battleId: 'invalid-world-version', transport });
  const port = createV3WorldPulsePort(adapter, { worldIdForShip: () => 'world:A' });
  const request = {
    requestId: 'tick:invalid-version',
    shipId: 'A',
    btu: 5,
    pulseId: 'pulse:5',
    roundIndex: 0,
    pulseIndex: 1,
  };

  await port.resolve(request);
  const decision = port.submit(request);
  assert.equal(decision.status, 'unknown');
  assert.equal(decision.payload.reason, 'WORLD_CHECKPOINT_VERSION_INVALID');
  assert.equal(adapter.listResults().length, 0);
});

test('concurrent reconciliation calls for one RequestId share one submission and Inbox commit', async () => {
  const transport = fakeTransport(async () => ({
    status: 'accepted',
    body: { worldId: 'world:A', worldVersion: 12, readyOrders: [] },
  }));
  transport.capabilities = {
    multiWorld: true,
    durableRequestIdempotency: true,
    requestReconciliation: true,
    persistentInbox: true,
    worldCheckpoint: true,
  };
  const adapter = createV3Adapter({ battleId: 'single-flight', transport });
  const port = createV3WorldPulsePort(adapter, {
    worldIdForShip: (shipId) => `world:${shipId}`,
  });
  const request = {
    requestId: 'tick:single-flight',
    shipId: 'A',
    btu: 10,
    pulseId: 'pulse:10',
    roundIndex: 0,
    pulseIndex: 2,
  };

  const results = await Promise.all([port.resolve(request), port.resolve(request)]);
  assert.deepEqual(results[0], results[1]);
  assert.equal(results[0].status, 'accepted');
  assert.equal(transport.calls.length, 1);
  assert.equal(adapter.listResults().length, 1);
  assert.equal(adapter.listResults()[0].inboxCommitted, true);
  assert.equal(port.submit(request).status, 'accepted');
});

test('Unknown Tick reconciles through the same RequestId before Inbox commit', async () => {
  const calls = [];
  const transport = fakeTransport(async (request) => {
    calls.push(request.requestId);
    throw new Error('response lost');
  });
  transport.capabilities = {
    multiWorld: true,
    durableRequestIdempotency: true,
    requestReconciliation: true,
    persistentInbox: true,
    worldCheckpoint: true,
  };
  transport.reconcile = async (requestIds) => requestIds.map((requestId) => ({
    requestId,
    status: 'accepted',
    body: { worldId: 'world:A', worldVersion: 9, readyOrders: [{ orderRef: 'order:vent', state: 'Ready' }] },
  }));
  const adapter = createV3Adapter({ battleId: 'space-battle', transport });
  const port = createV3WorldPulsePort(adapter, {
    worldIdForShip: (shipId) => `world:${shipId}`,
    isEligible: () => true,
  });
  const request = {
    requestId: 'tick:A:unknown', shipId: 'A', btu: 5,
    pulseId: 'pulse:5', roundIndex: 0, pulseIndex: 1,
  };
  await port.resolve(request);
  const decision = port.submit(request);
  assert.equal(decision.status, 'accepted');
  assert.equal(decision.payload.worldVersion, 9);
  assert.deepEqual(calls, ['tick:A:unknown']);
  assert.equal(adapter.listRequests()[0].requestId, 'tick:A:unknown');
  assert.equal(adapter.listResults()[0].inboxCommitted, true);
});
