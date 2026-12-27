import test from "node:test";
import assert from "node:assert/strict";
import { createBattleFeature } from "../../src/AtbDuel.Host/wwwroot/js/features/battle.js";

test("battle feature owns workspace panel projection", () => {
  const toggles = {};
  const makeElement = () => ({
    classList: { toggle(name, value) { toggles[name] = value; } },
    querySelectorAll: () => [],
  });
  const elements = new Map();
  for (const id of ["battleWorkspaceNav", "battleMainCol", "battleSideCol", "battleRoot",
    "battlePanel", "domainPanel", "resultPanel", "sessionPanel", "telemetryPanel", "timelinePanel"]) {
    elements.set(id, makeElement());
  }
  const feature = createBattleFeature({
    $: id => elements.get(id), getBattleActiveTab: () => "domain",
    getState: () => ({ view: null }), getMetaInfo: () => null, getApiVersion: () => "-",
    isPublicView: () => false, sideLabel: String, updatePublicViewControl: () => {},
    updateMetaDisplay: () => {}, getBattleUi: () => ({}), prepOptionContext: () => ({ candidates: [] }),
    isAwaitingHandoff: () => false, htmlEscape: String, roleDisplayName: String, weaponName: String,
  });
  feature.renderBattleWorkspace();
  assert.equal(toggles["workspace-panel-hidden"], true);
  assert.equal(toggles["workspace-column-hidden"], true);
  feature.renderBoard();
});
