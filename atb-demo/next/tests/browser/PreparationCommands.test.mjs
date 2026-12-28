import test from "node:test";
import assert from "node:assert/strict";
import { createPreparationCommands } from "../../src/AtbDuel.Host/wwwroot/js/features/preparation-commands.js";

globalThis.window = { confirm: () => true };

function createFeature(options = {}) {
  const calls = { requests: [], states: [], notices: [], editing: [] };
  const state = options.state ?? { preparation: { view: { revision: 9 } } };
  const feature = createPreparationCommands({
    getState: () => state,
    isBusy: () => false,
    setBusy: () => {},
    setState: (next) => { calls.states.push(next); },
    setPrepEditing: (value) => { calls.editing.push(value); },
    setPrepNotice: (value) => { calls.notices.push(value); },
    render: () => {},
    submitPreparation: async () => {},
    requestJson: async (url, payload) => {
      calls.requests.push({ url, payload });
      return options.response ?? { accepted: true, reject: null, state };
    },
    API: {
      createSkillInstance: "/api/collection/skill/create",
      deleteSkillInstance: "/api/collection/skill/delete",
    },
    prepProducerWire: (item) => item.definition,
    prepWorkbenchWire: (item) => item.definition,
  });
  feature.calls = calls;
  return feature;
}

const LATEST = { preparation: { view: { revision: 12 } } };

test("创建技能卷轴被接受时刷新投影并清空编辑器", async () => {
  const feature = createFeature({ response: { accepted: true, reject: null, state: LATEST } });
  await feature.createSkillInstance("sk_fire");
  assert.equal(feature.calls.requests.length, 1);
  assert.equal(feature.calls.requests[0].url, "/api/collection/skill/create");
  assert.equal(feature.calls.requests[0].payload.revision, 9);
  assert.deepEqual(feature.calls.states, [LATEST]);
  assert.deepEqual(feature.calls.editing, [{}]);
  assert.match(feature.calls.notices.at(-1), /已向当前玩家席位的独立技能库存添加卷轴/);
});

test("创建技能卷轴被拒绝时刷新到最新投影并保留未保存的编辑器内容", async () => {
  const feature = createFeature({ response: { accepted: false, reject: "StaleRevision", state: LATEST } });
  await feature.createSkillInstance("sk_fire");
  assert.deepEqual(feature.calls.states, [LATEST]);
  assert.deepEqual(feature.calls.editing, []);
  assert.match(feature.calls.notices.at(-1), /未接受/);
  assert.match(feature.calls.notices.at(-1), /StaleRevision/);
});

test("删除技能卷轴被拒绝时同样不丢未保存的编辑器内容", async () => {
  const feature = createFeature({ response: { accepted: false, reject: "StaleRevision", state: LATEST } });
  await feature.deleteSkillInstance("seat:0/skill:sk_fire");
  assert.equal(feature.calls.requests[0].url, "/api/collection/skill/delete");
  assert.deepEqual(feature.calls.states, [LATEST]);
  assert.deepEqual(feature.calls.editing, []);
  assert.match(feature.calls.notices.at(-1), /未接受/);
});

test("删除技能卷轴被接受时刷新投影并清空编辑器", async () => {
  const feature = createFeature({ response: { accepted: true, reject: null, state: LATEST } });
  await feature.deleteSkillInstance("seat:0/skill:sk_fire");
  assert.deepEqual(feature.calls.states, [LATEST]);
  assert.deepEqual(feature.calls.editing, [{}]);
  assert.match(feature.calls.notices.at(-1), /已从玩家席位库存删除该技能实例/);
});
