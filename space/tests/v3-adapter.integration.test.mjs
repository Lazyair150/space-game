import assert from 'node:assert/strict';
import test from 'node:test';
import {
  V3_REQUEST_KIND,
  V3_REQUEST_STATE,
  createV3Adapter,
  createV3HttpTransport,
} from '../src/battle/v3-adapter.js';

const baseUrl = process.env.V3_BASE_URL;

test(
  '真实 V3 HTTP：状态读取、订单创建、选择与 Tick',
  { skip: !baseUrl },
  async () => {
    const transport = createV3HttpTransport({ baseUrl });
    const adapter = createV3Adapter({ battleId: 'space-integration', transport });

    const stateRead = await adapter.submit({
      requestId: 'it-state-before',
      kind: V3_REQUEST_KIND.STATE_READ,
    });
    assert.equal(stateRead.state, V3_REQUEST_STATE.ACCEPTED);
    const before = stateRead.orderRef?.body ?? stateRead.orderRef;
    const beforeState = await (await fetch(`${baseUrl.replace(/\/+$/, '')}/api/state`)).json();
    const beforeCount = beforeState.orders.length;

    const created = await adapter.submit({
      requestId: 'it-order-create',
      kind: V3_REQUEST_KIND.ORDER_CREATE,
      payload: {
        config: {
          type: 'A',
          demand: [{ shape: '圆', liquid: '空', count: 1 }],
        },
      },
    });
    assert.equal(created.state, V3_REQUEST_STATE.ACCEPTED);

    const afterCreate = await (await fetch(`${baseUrl.replace(/\/+$/, '')}/api/state`)).json();
    assert.equal(afterCreate.orders.length, beforeCount + 1);

    const selected = await adapter.submit({
      requestId: 'it-order-select',
      kind: V3_REQUEST_KIND.ORDER_SELECT,
      payload: { index: afterCreate.orders.length - 1 },
    });
    assert.equal(selected.state, V3_REQUEST_STATE.ACCEPTED);

    const ticked = await adapter.submit({
      requestId: 'it-tick',
      kind: V3_REQUEST_KIND.BATTLE_TICK,
    });
    assert.equal(ticked.state, V3_REQUEST_STATE.ACCEPTED);

    assert.equal(adapter.listRequests().length, 4);
    assert.equal(adapter.listResults().length, 0);
    void before;
  },
);
