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
  assert.equal(requests.length, 1);
  assert.equal(requests[0].url, "/api/intent");
  assert.equal(requests[0].payload.kind, "AdvanceTick");
  assert.equal(typeof requests[0].payload.commandId, "string");
  assert.ok(requests[0].payload.commandId.length > 0);
});

test("an identical intent retry after transport failure reuses its command id", async () => {
  let busy = false;
  const requests = [];
  let attempts = 0;
  const commands = createBattleCommands({
    getState: () => ({ view: { status: "Active" } }),
    setState: () => {},
    getBusy: () => busy,
    setBusy: value => { busy = value; },
    battleUi: { autoTick: false, ticking: false, submitting: false, syncing: false, timer: null },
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
      if (attempts++ === 0) throw new Error("connection dropped after submit");
      return { ack: { accepted: true }, state: { view: { status: "Active" } } };
    },
    API: { draft: "/api/draft", intent: "/api/intent" },
  });

  await commands.submitIntent({ kind: "AdvanceTick" });
  await commands.submitIntent({ kind: "AdvanceTick" });
  assert.equal(requests.length, 2);
  assert.equal(requests[0].payload.commandId, requests[1].payload.commandId);
  assert.ok(requests[0].payload.commandId);
});

test("board click accepts center-cell pattern buttons carrying data-combat-position", () => {
  const battleUi = {
    syncing: false, submitting: false, history: [],
    composer: { order: "PrepFirst", prep: null, combat: null },
  };
  const commands = createBattleCommands({
    getState: () => ({ view: { status: "Active" } }),
    setState: () => {},
    getBusy: () => false,
    setBusy: () => {},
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
    requestJson: async () => ({ accepted: true, state: { availableActions: [], draft: { view: null } } }),
    API: { draft: "/api/draft", intent: "/api/intent" },
    setNotice: () => {},
  });
  const button = {
    dataset: {
      combatPosition: "P1-1",
      combatAction: "combat.use_skill",
      combatTarget: "",
      skillInstance: "skill-1",
      skillPlan: "order-1",
      orderId: "101",
      orderVersion: "token-1",
    },
  };
  commands.onBoardClick({ target: { closest: selector => selector.includes("data-combat-position") ? button : null } });

  assert.deepEqual(battleUi.composer.combat, {
    kind: "Skill",
    targetUnitId: null,
    targetPositionId: "P1-1",
    skillInstanceId: "skill-1",
    skillOrderInstanceId: "order-1",
    optionId: 101,
    optionVersion: "token-1",
  });
});
