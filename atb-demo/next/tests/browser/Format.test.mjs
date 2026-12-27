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
