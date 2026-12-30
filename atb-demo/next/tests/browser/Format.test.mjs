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
import { attackContributionRows, buildHitTimeline, buildSkillTrace, describeDamageBreakdown, describePatternSemantics, describePatternSummary, describeSkillTier, describeTargetingExplanation, describeWeaponSemantics, patternAffectedLabel } from "../../src/AtbDuel.Host/wwwroot/js/core/combat-semantics.js";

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
  assert.equal(describePatternSummary({
    centerAnchored: true, patternWidth: 2, affected: "Both", requiresOccupant: false, blocker: "FirstUnit",
  }), "中心格锚定 · 形式宽度 2 · 友伤 · 可施放空格 · 首个占位单位阻拦");
  assert.equal(describePatternSummary({ patternWidth: 1, blocker: "None" }), "允许越过前排");
  assert.equal(describePatternSummary(null), "");
});

test("attack contribution rows explain projected weapon and skill data without recomputing damage", () => {
  const actor = { physicalAttack: 17, magicAttack: 9 };
  const weapon = {
    attackKind: "Physical", attributeGrade: "A", physicalCoefficientBasisPoints: 2500,
    damagePanel: [{ channel: "Strike", amount: 5 }, { channel: "Fire", amount: 2 }],
    hitCount: 2, segmentMultipliersBasisPoints: [10000, 7500],
    targetMode: "Random", range: 3, blocker: "FirstUnit",
    patternWidth: 1, affected: "Enemy", centerAnchored: false, requiresOccupant: true,
  };
  const rows = attackContributionRows(actor, weapon, null);
  const byLabel = Object.fromEntries(rows.map((row) => [row.label, row.text]));
  assert.match(byLabel["攻击属性来源"], /物理攻击 17 · 等级 A · 系数 2500bp/);
  assert.equal(byLabel["武器 / 技能面板"], "打击 5 + 火 2");
  assert.equal(byLabel["分段倍率"], "第1段 100% / 第2段 75%");
  assert.match(byLabel["目标模式"], /随机/);
  assert.match(byLabel["射程与阻挡"], /射程 3 · 首个占位单位截断射线/);
  const magicSkill = {
    effect: "Damage", attackKind: "Magic", attributeGrade: "S", attributeCoefficientBasisPoints: 3000,
    effects: [{ channel: "Water", amount: 8 }], hitCount: 1,
    targetMode: "Group", range: 2, blocker: "None",
    patternWidth: 3, affected: "Both", centerAnchored: true, requiresOccupant: false,
  };
  const skillRows = Object.fromEntries(attackContributionRows(actor, weapon, magicSkill).map((row) => [row.label, row.text]));
  assert.match(skillRows["攻击属性来源"], /魔法攻击 9 · 等级 S · 系数 3000bp/);
  assert.equal(skillRows["武器 / 技能面板"], "水 8");
  assert.match(skillRows["目标模式"], /群体/);
});

test("targeting explanation renders authoritative blocker and blocked units", () => {
  const text = describeTargetingExplanation({
    source: "当前武器", direction: 1, rayCells: [4, 5], patternCells: [4, 5],
    blockerUnitId: 2, blockedUnitIds: [3], legalUnitIds: [2],
  }, (id) => `角色#${id}`);
  assert.match(text, /射线 → 4→5/);
  assert.match(text, /阻挡单位 角色#2/);
  assert.match(text, /受阻目标 角色#3/);
  assert.match(text, /可命中 角色#2/);
});

test("hit timeline groups segment damage and death events by cause sequence", () => {
  const events = [
    { sequence: 1, revision: 1, kind: "ActionStepExecuted", causeSequence: null },
    { sequence: 2, revision: 1, kind: "DamageDealt", causeSequence: 1, targetUnitId: 2, beforeHp: 10, afterHp: 4 },
    { sequence: 3, revision: 1, kind: "DamageDealt", causeSequence: 1, targetUnitId: 2, beforeHp: 4, afterHp: 0 },
    { sequence: 4, revision: 1, kind: "UnitDied", causeSequence: 1, targetUnitId: 2 },
    { sequence: 5, revision: 1, kind: "DamageDealt", causeSequence: 1, targetUnitId: 3, beforeHp: 12, afterHp: 6 },
  ];
  const timelines = buildHitTimeline(events, (id) => `单位#${id}`);
  assert.equal(timelines.length, 1);
  assert.equal(timelines[0].segments.length, 4);
  assert.match(timelines[0].segments[2].text, /倒下，后续段重新解析存活目标/);
  assert.equal(timelines[0].segments[3].targetUnitId, 3);
});

test("damage settlement detail expands packet, defense and final result", () => {
  const detail = describeDamageBreakdown({
    unitId: 1, weaponId: "w17", causeSequence: 9, beforeHp: 10, afterHp: 3,
    damageOutcomes: [{
      channel: "Strike", layer: "Physical", rawDamageFixed: 70000,
      armorConsumptionFixed: 70000, armorSpentFixed: 40000, overflowFixed: 30000,
      brokeArmor: true, bypassedArmor: false,
    }],
  }, () => "铁胎弓");
  assert.match(detail, /攻击方：单位 #1 · 武器 铁胎弓 · 起因事件 #9/);
  assert.match(detail, /伤害包（按通道，目标无关）：打击 原始 7/);
  assert.match(detail, /目标防御结算/);
  assert.match(detail, /击穿护甲/);
  assert.match(detail, /最终结果：打击 HP 溢出 3 · 目标 HP 10→3/);
});

test("skill trace filters events by skill instance", () => {
  const events = [
    { sequence: 1, kind: "OrderActionResolved", skillInstanceId: "s1" },
    { sequence: 2, kind: "DamageDealt", skillInstanceId: "s1" },
    { sequence: 3, kind: "DamageDealt", skillInstanceId: "s2" },
  ];
  assert.deepEqual(buildSkillTrace(events, "s1").map((e) => e.sequence), [1, 2]);
  assert.deepEqual(buildSkillTrace(events, null), []);
});
