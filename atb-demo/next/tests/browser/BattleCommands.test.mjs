import test from "node:test";
import assert from "node:assert/strict";
import { createBattleCommands, rejectDescription } from "../../src/AtbDuel.Host/wwwroot/js/features/battle-commands.js";

test("rejectDescription preserves action reject code and step index", () => {
  assert.equal(rejectDescription(null, null), "Rejected");
  assert.equal(rejectDescription("DraftNotOpen", null), "DraftNotOpen");
  assert.equal(rejectDescription("DraftNotOpen", { code: "UnknownAction", stepIndex: 1 }), "DraftNotOpen / UnknownAction（步骤 2）");
});

test("battle commands route draft writes through injected host API", async () => {
  let state = { view: { battle: { revision: 4 } } };
  let busy = false;
  const requests = [];
  const notices = [];
  const commands = createBattleCommands({
    getState: () => state,
    setState: next => { state = next; },
    getBusy: () => busy,
    setBusy: value => { busy = value; },
    battleUi: { autoTick: true, syncing: false, submitting: false, ticking: false, timer: null },
    render: () => {},
    renderActionPanel: () => {},
    updateBattleControls: () => {},
    isPublicView: () => false,
    isAwaitingHandoff: () => false,
    cancelAutoTick: () => {},
    resetComposerState: () => {},
    buildComposerSteps: () => [],
    describeComposerError: String,
    pushComposerHistory: () => {},
    prepOptionContext: () => ({ candidates: [] }),
    setNotice: value => notices.push(value),
    requestJson: async (url, payload) => {
      requests.push({ url, payload });
      return { accepted: true, state: { ...state, draft: { draftId: "draft-1", depth: 0 } } };
    },
    API: { draft: "/api/draft", intent: "/api/intent" },
  });

  const result = await commands.submitDraft({ operation: "Open" });
  assert.equal(result.accepted, true);
  assert.deepEqual(requests, [{ url: "/api/draft", payload: { operation: "Open" } }]);
  assert.equal(state.draft.draftId, "draft-1");
  assert.equal(busy, false);
  assert.deepEqual(notices, [""]);
});

test("manual tick pauses auto tick and restores busy flag", async () => {
  let state = { view: { status: "Active", battle: { pendingUnitId: null } } };
  let busy = false;
  const battleUi = { autoTick: true, ticking: false, submitting: false, syncing: false, timer: null };
  const requests = [];
  const commands = createBattleCommands({
    getState: () => state,
    setState: next => { state = next; },
    getBusy: () => busy,
    setBusy: value => { busy = value; },
    battleUi,
    render: () => {},
    renderActionPanel: () => {},
    updateBattleControls: () => {},
    isPublicView: () => false,
    isAwaitingHandoff: () => false,
    cancelAutoTick: () => {},
    resetComposerState: () => {},
    buildComposerSteps: () => [],
    describeComposerError: String,
    pushComposerHistory: () => {},
    prepOptionContext: () => ({ candidates: [] }),
    setNotice: () => {},
    requestJson: async (url, payload) => {
      requests.push({ url, payload });
      return { ack: { accepted: true }, state: { ...state, view: { ...state.view, battle: { revision: 5 } } } };
    },
    API: { draft: "/api/draft", intent: "/api/intent" },
  });

  await commands.tickOnce(true);
  assert.equal(battleUi.autoTick, false);
  assert.equal(battleUi.ticking, false);
  assert.equal(busy, false);
  assert.deepEqual(requests, [{ url: "/api/intent", payload: { kind: "AdvanceTick" } }]);
});
