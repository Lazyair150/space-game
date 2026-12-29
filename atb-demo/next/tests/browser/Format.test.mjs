import test from "node:test";
import assert from "node:assert/strict";
import {
  sideName,
  orderStageLabel,
  liquidLabel,
  producerOutputLabel,
  capacityLabel,
  htmlEscape,
} from "../../src/AtbDuel.Host/wwwroot/js/core/format.js";
import { describePatternSemantics, describeSkillTier, describeWeaponSemantics, formatDamageOutcomes, patternAffectedLabel } from "../../src/AtbDuel.Host/wwwroot/js/core/combat-semantics.js";

test("shared formatters preserve established labels", () => {
  assert.equal(sideName("Player0"), "玩家一");
  assert.equal(sideName("Player1"), "玩家二");
  assert.equal(sideName(null), "");
  assert.equal(orderStageLabel("WaitingBench"), "等待工作台");
  assert.equal(orderStageLabel("unknown"), "unknown");
  assert.equal(orderStageLabel(null), "-");
  assert.equal(liquidLabel(1), "阴液");
  assert.equal(liquidLabel(2), "阳液");
  assert.equal(liquidLabel(0), "无液");
  assert.equal(producerOutputLabel("EmptyJar"), "空罐");
  assert.equal(producerOutputLabel("Jar"), "预装罐");
  assert.equal(producerOutputLabel("BulkLiquid"), "散装液");
  assert.equal(capacityLabel(2147483647), "∞（未设限）");
  assert.equal(capacityLabel(12), "12");
});

test("HTML formatter escapes markup and quotes", () => {
  assert.equal(htmlEscape(`<tag a="b">'&'</tag>`), "&lt;tag a=&quot;b&quot;&gt;&#39;&amp;&#39;&lt;/tag&gt;");
  assert.equal(htmlEscape(null), "");
});

test("pattern semantics describe range-independent pattern fields", () => {
  assert.equal(patternAffectedLabel("Both"), "敌友双方");
  assert.equal(patternAffectedLabel("Enemy"), "敌方");
  assert.equal(patternAffectedLabel(null), null);
  const meteor = {
    patternWidth: 2, affected: "Both", requiresOccupant: false, centerAnchored: true,
    blocker: "None", canSelectTargetsBehindUnits: true,
  };
  const text = describePatternSemantics(meteor);
  assert.match(text, /形式宽度 2/);
  assert.match(text, /作用 敌友双方/);
  assert.match(text, /中心格锚定/);
  assert.match(text, /可施放空格/);
  assert.match(text, /允许越过前排/);
  assert.doesNotMatch(describePatternSemantics({ ...meteor, centerAnchored: false }), /中心格锚定/);
  assert.match(describeWeaponSemantics({ ...meteor, attackKind: "Physical", hitCount: 1 }), /形式宽度 2/);
  assert.match(describeSkillTier({ ...meteor, effect: "Damage", hitCount: 1 }), /作用 敌友双方/);
  assert.match(describePatternSemantics({ patternWidth: 1, affected: "Enemy", blocker: "FirstUnit" }), /首个占位单位阻拦/);
  assert.match(describePatternSemantics({
    patternWidth: 1, affected: "Enemy", centerAnchored: true, blocker: "FirstUnit",
  }), /作用 敌方 · 中心格锚定 · 首个占位单位阻拦/);
  assert.match(describeSkillTier({
    effect: "Heal", patternWidth: 3, affected: "Ally", centerAnchored: true, requiresOccupant: true,
  }), /固定治疗.*形式宽度 3 · 作用 己方 · 中心格锚定/);
});

test("damage outcome formatting preserves all four fixed-point decimal places", () => {
  const text = formatDamageOutcomes([{
    channel: "Strike",
    rawDamageFixed: 49,
    armorConsumptionFixed: 49,
    armorSpentFixed: 0,
    overflowFixed: 49,
    bypassedArmor: false,
    brokeArmor: false,
  }]);
  assert.equal(
    text,
    "打击：原始 0.0049 · 抵甲需求 0.0049 · 实际耗甲 0 · HP 溢出 0.0049",
  );

  const precise = formatDamageOutcomes([{
    channel: "Fire",
    rawDamageFixed: 123456,
    armorConsumptionFixed: 100001,
    armorSpentFixed: 100000,
    overflowFixed: 1,
  }]);
  assert.match(precise, /原始 12.3456/);
  assert.match(precise, /抵甲需求 10.0001/);
  assert.match(precise, /实际耗甲 10/);
  assert.match(precise, /HP 溢出 0.0001/);
});
