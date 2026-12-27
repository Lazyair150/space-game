import test from "node:test";
import assert from "node:assert/strict";
import { createDomainFeature } from "../../src/AtbDuel.Host/wwwroot/js/features/domain.js";

function createFeature(getState) {
  return createDomainFeature({
    button: () => ({}),
    capacityLabel: String,
    el: (tag, className = "", text = "") => ({ tag, className, textContent: String(text), children: [], appendChild(child) { this.children.push(child); } }),
    EXECUTION_STATE_LABELS: [],
    focusEventRow: () => {},
    getState,
    htmlEscape: value => String(value ?? ""),
    liquidLabel: String,
    MODULE_KINDS: {},
    orderStageLabel: value => value ?? "-",
    prepChannelName: value => value,
    prepShapeId: value => value,
    producerOutputLabel: String,
    weaponName: value => value,
  });
}

test("domain feature reads the shared state projection and formats event facts", () => {
  const view = {
    battle: { pendingUnitId: 7, units: [{ unitId: 7, roleName: "先锋" }] },
    ownUnits: [{ unitId: 7, dead: false }],
  };
  const feature = createFeature(() => ({ view }));
  assert.equal(feature.ownUnit(), view.ownUnits[0]);
  assert.equal(feature.unitName(7), "先锋");
  assert.equal(feature.unitRef(7), "先锋 · 单位号 7");
  assert.equal(feature.formatEvent({ unitId: 7, amount: 3 }), "先锋 · 单位号 7 · 数值 3");
  assert.equal(feature.resourceZoneLabel(0), "资源区");
});

test("domain feature keeps resource shape projection local", () => {
  const feature = createFeature(() => null);
  assert.equal(feature.resourceShapeMeta("木").symbol, "◆");
  assert.equal(feature.resourceShapeMeta("unknown").symbol, "◇");
});
