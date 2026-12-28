import test from "node:test";
import assert from "node:assert/strict";
import { createSessionCommands } from "../../src/AtbDuel.Host/wwwroot/js/features/session-commands.js";

const elements = new Map();
function element(id) {
  if (!elements.has(id)) elements.set(id, {
    id, value: "", textContent: "", disabled: false, open: false,
    classList: { add() {}, remove() {} },
    children: [], appendChild(child) { this.children.push(child); return child; },
  });
  return elements.get(id);
}
globalThis.document = {
  getElementById: element,
  createElement: tag => element(tag),
  createTextNode: text => ({ textContent: String(text) }),
};

function createFixture() {
  const ui = {
    busy: false, prepNotice: "", prepEditing: { 0: { stale: true } }, formationEditing: { 0: true },
    prepActiveTab: "individuals", prepCompositionSubTab: "identity",
    orderTargets: { 1: true }, skillTargets: { 1: true }, handoff: null,
    lastSeed: null, publicViewMode: false, battleActiveTab: "battle",
    metaInfo: null, apiVersion: "v6", conceptCatalog: [], prototypeCatalogFilters: { query: "", category: "all" },
  };
  let state = { seed: 77, preparation: { view: { stage: "PreparingPlayer0", actingSeat: "Player0", revision: 3 } } };
  let notices = [];
  let renders = 0;
  let resets = 0;
  const requests = [];
  const commands = createSessionCommands({
    getState: () => state,
    setState: next => { state = next; },
    ui,
    render: () => { renders++; },
    renderHandoff: () => {},
    setNotice: value => notices.push(value),
    updateMetaDisplay: () => {},
    updateBattleControls: () => {},
    seatDisplayName: value => value,
    sideLabel: value => value,
    onNewGame: () => { resets++; },
    requestJson: async (url, payload) => {
      requests.push({ url, payload });
      if (url === "/api/new") return { seed: 99, preparation: { view: { stage: "PreparingPlayer0", actingSeat: "Player0", revision: 1 } } };
      return { accepted: true, state: { seed: 99, preparation: { view: { stage: "PreparingPlayer1", actingSeat: "Player1", revision: 4 } } } };
    },
    API: { concepts: "/api/concepts", preparation: "/api/preparation", handoff: "/api/handoff", newGame: "/api/new", state: "/api/state" },
  });
  return { commands, ui, getState: () => state, setState: next => { state = next; }, getNotices: () => notices, getRenders: () => renders, getResets: () => resets, requests };
}

test("Lock handoff clears stale preparation editing state and queues the next seat", async () => {
  const f = createFixture();
  const result = await f.commands.submitPreparation({ operation: "Lock", revision: 3 });
  assert.equal(result.accepted, true);
  assert.deepEqual(f.ui.handoff, { seat: "Player1", fromSeat: "Player0", seed: 99, purpose: "draft" });
  assert.deepEqual(f.ui.prepEditing, {});
  assert.deepEqual(f.ui.formationEditing, {});
  assert.deepEqual(f.ui.orderTargets, {});
  assert.equal(f.ui.prepNotice, "");
  assert.equal(f.ui.lastSeed, 99);
  assert.equal(f.getRenders(), 1);
  assert.equal(f.getState(), null);
});

test("concept replacement sends revision and reports rejected selection through prepNotice", async () => {
  const f = createFixture();
  await f.commands.submitConceptSelection("battlefield", "duel");
  assert.deepEqual(f.requests, [{ url: "/api/concepts", payload: { revision: 3, battlefield: "duel" } }]);
  assert.equal(f.ui.busy, false);
  assert.equal(f.ui.prepNotice, "");
  assert.equal(f.getState().preparation.view.revision, 4);
});

test("preserved archive blocks preparation writes before any HTTP request", async () => {
  const f = createFixture();
  f.setState({ ...f.getState(), characterCollection: { archiveWarning: "archive.schema.unsupported:3" } });
  const result = await f.commands.submitPreparation({ operation: "SetSlot", revision: 3, slotIndex: 0 });
  assert.equal(result, null);
  assert.deepEqual(f.requests, []);
  assert.match(f.ui.prepNotice, /只读保护.*archive\.schema\.unsupported:3/);
  assert.equal(f.ui.busy, false);
});
