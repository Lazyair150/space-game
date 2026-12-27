import test from "node:test";
import assert from "node:assert/strict";
import { $, el, button, setNotice } from "../../src/AtbDuel.Host/wwwroot/js/core/dom.js";

test("shared DOM helpers create and wire elements without owning feature state", () => {
  const elements = new Map();
  globalThis.document = {
    getElementById: id => elements.get(id) ?? null,
    createElement: tag => ({
      tagName: tag,
      className: "",
      textContent: "",
      type: "",
      listeners: {},
      addEventListener(name, handler) { this.listeners[name] = handler; },
    }),
  };

  const node = el("span", "muted", 42);
  assert.equal(node.tagName, "span");
  assert.equal(node.className, "muted");
  assert.equal(node.textContent, "42");

  let clicked = false;
  const action = button("run", () => { clicked = true; }, "primary");
  assert.equal(action.type, "button");
  action.listeners.click();
  assert.equal(clicked, true);

  elements.set("notice", { className: "", textContent: "", classList: { remove() {} } });
  setNotice("");
  assert.equal($("notice").className, "toast hidden");
  assert.equal($("missing"), null);
});
