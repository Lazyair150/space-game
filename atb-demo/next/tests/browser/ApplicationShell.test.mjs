import test from "node:test";
import assert from "node:assert/strict";
import { createApplicationShell } from "../../src/AtbDuel.Host/wwwroot/js/features/application-shell.js";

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

function createFixture(initialState) {
  const ui = { busy: false, lastSeed: null, publicViewMode: false, prepNotice: "" };
  const battleUi = { autoTick: true, timer: null };
  let state = initialState;
  const calls = [];
  const response = {
    ok: true,
    json: async () => ({ seed: 12, view: { status: "Active", battle: { pendingUnitId: null } } }),
  };
  const shell = createApplicationShell({
    getState: () => state,
    setState: next => { state = next; calls.push("setState"); },
    ui,
    setNotice: value => calls.push("notice:" + value),
    isPublicView: () => ui.publicViewMode,
    renderBoard: () => calls.push("renderBoard"),
    renderActionPanel: () => calls.push("renderActionPanel"),
    renderSideSummary: () => calls.push("renderSideSummary"),
    renderTelemetry: () => calls.push("renderTelemetry"),
    renderDomainPanel: () => calls.push("renderDomainPanel"),
    renderResultPanel: () => calls.push("renderResultPanel"),
    renderBattleHandoff: () => calls.push("renderBattleHandoff"),
    renderPreparation: () => calls.push("renderPreparation"),
    renderHeader: () => calls.push("renderHeader"),
    renderEvents: () => calls.push("renderEvents"),
    renderBattleWorkspace: () => calls.push("renderBattleWorkspace"),
    renderHandoff: () => calls.push("renderHandoff"),
    rememberCatalog: () => calls.push("rememberCatalog"),
    updateReadOnlyReplayControls: () => calls.push("updateReadOnlyReplayControls"),
    updateBattleControls: () => calls.push("updateBattleControls"),
    cancelAutoTick: () => calls.push("cancelAutoTick"),
    syncBattleTurnFromState: () => calls.push("syncBattleTurnFromState"),
    scheduleAutoTick: () => calls.push("scheduleAutoTick"),
    resetBattleRuntime: () => calls.push("resetBattleRuntime"),
    resetComposerState: () => calls.push("resetComposerState"),
    battleUi,
    onNewGame: () => calls.push("onNewGame"),
    requestJson: async (url, payload) => { calls.push("request:" + url); return { seed: 12 }; },
    API: { state: "/api/state", newGame: "/api/new" },
  });
  return { shell, ui, battleUi, calls, getState: () => state, response };
}

test("render dispatches preparation or battle projection with no duplicated state owner", () => {
  const prep = createFixture({ seed: 5, preparation: { view: { stage: "PreparingPlayer0" } } });
  prep.shell.render();
  assert.equal(prep.ui.lastSeed, 5);
  assert.ok(prep.calls.includes("renderPreparation"));
  assert.ok(prep.calls.includes("cancelAutoTick"));
  assert.ok(!prep.calls.includes("renderBoard"));

  const battle = createFixture({ seed: 8, view: { status: "Active", battle: {} } });
  battle.shell.render();
  assert.ok(battle.calls.includes("renderBoard"));
  assert.ok(battle.calls.includes("renderEvents"));
  assert.ok(battle.calls.includes("scheduleAutoTick"));
  assert.ok(!battle.calls.includes("renderPreparation"));
});

test("handoff view toggle requests spectator projection and pauses auto tick", async () => {
  const f = createFixture({ seed: 8, view: { status: "Active", battle: { pendingUnitId: null } } });
  const urls = [];
  f.response.json = async () => ({ seed: 8, view: { status: "Active", viewer: "Spectator", battle: { pendingUnitId: null } } });
  // Exercise togglePublicView through a stubbed fetch by inspecting its state effects.
  globalThis.fetch = async url => { urls.push(url); return f.response; };
  await f.shell.togglePublicView();
  assert.equal(f.ui.publicViewMode, true);
  assert.equal(f.battleUi.autoTick, false);
  assert.ok(f.calls.includes("cancelAutoTick"));
  assert.ok(f.calls.includes("resetComposerState"));
  assert.ok(urls.some(url => url === "/api/state?viewer=Spectator"));
});
