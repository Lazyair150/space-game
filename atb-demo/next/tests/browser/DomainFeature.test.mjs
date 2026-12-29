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

test("damage event formatting prefers structured outcomes and uses Detail only as a legacy fallback", () => {
  const view = {
    battle: { units: [{ unitId: 7, roleName: "先锋" }, { unitId: 8, roleName: "守卫" }] },
    ownUnits: [],
  };
  const feature = createFeature(() => ({ view }));
  const structured = feature.formatEvent({
    kind: "DamageDealt",
    unitId: 7,
    targetUnitId: 8,
    amount: 0,
    beforeHp: 10,
    afterHp: 10,
    detail: "Strike:1:2:1",
    damageOutcomes: [{
      channel: "Strike",
      rawDamageFixed: 49,
      armorConsumptionFixed: 49,
      armorSpentFixed: 0,
      overflowFixed: 49,
      bypassedArmor: false,
      brokeArmor: false,
    }],
  });

  assert.match(structured, /逐通道结算 打击：原始 0\\.0049 · 抵甲需求 0\\.0049 · 实际耗甲 0 · HP 溢出 0\\.0049/);
  assert.doesNotMatch(structured, /承伤（兼容摘要）/);

  const legacy = feature.formatEvent({ kind: "DamageDealt", detail: "Strike:1:2:1" });
  assert.match(legacy, /承伤（兼容摘要）Strike:吸甲1\\/溢出2\\/破甲/);
});

test("domain feature keeps resource shape projection local", () => {
  const feature = createFeature(() => null);
  assert.equal(feature.resourceShapeMeta("木").symbol, "◆");
  assert.equal(feature.resourceShapeMeta("unknown").symbol, "◇");
});
