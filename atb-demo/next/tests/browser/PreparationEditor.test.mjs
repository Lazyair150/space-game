import test from "node:test";
import assert from "node:assert/strict";
import { createPreparationEditor } from "../../src/AtbDuel.Host/wwwroot/js/features/preparation-editor.js";

function node(tag, className = "", text = "") {
  return {
    tag,
    className,
    textContent: String(text),
    children: [],
    dataset: {},
    appendChild(child) { this.children.push(child); return child; },
    setAttribute(key, value) { this[key] = value; },
    addEventListener() {},
  };
}

globalThis.document = {
  createElement: tag => node(tag),
  createTextNode: text => ({ textContent: String(text) }),
};

function textOf(node) {
  return [node.textContent ?? "", ...(node.children ?? []).map(textOf)].join(" ");
}

function createFeature(state, options = {}) {
  const notices = [];
  return {
    notices,
    feature: createPreparationEditor({
      getState: () => state,
      render: () => {},
      getPrepNotice: () => "",
      setPrepNotice: value => notices.push(value),
      getPrepEditing: () => ({}),
      setPrepEditing: () => {},
      prepShapeId: shape => (typeof shape === "string" ? shape : shape?.value ?? ""),
      prepShapeValue: id => (id ? { value: id } : null),
      buildPrototypeCard: () => node("section"),
      sideName: value => value,
      savePrepSlot: () => {},
      startEditingSlot: () => {},
      submitPreparation: () => {},
      configureSkillOrders: () => {},
      createSkillInstance: () => {},
      deleteSkillInstance: () => {},
      ...options,
    }),
  };
}

test("preparation editor keeps absent role, inventory and modules as explicit legal states", () => {
  const prep = { roles: [], weapons: [], armors: [], skills: [], shapes: [], producers: [], workbenches: [], weaponCategories: [] };
  const state = { preparation: { view: { skillInventory: { instances: [] } } }, characterCollection: {} };
  const { feature } = createFeature(state);

  const managers = feature.prepEditorManagers({ slotIndex: 0 }, {}, null);
  assert.match(textOf(managers), /请先选择角色个体/);

  const skillEditor = feature.prepSkillEquipmentEditor(prep, { characterSkillInstanceIds: [], currentWeaponSkillInstanceIds: [], reserveWeaponSkillInstanceIds: [] }, { skillSlotCapacity: 1 });
  assert.match(textOf(skillEditor), /当前没有拥有的技能实例/);
});

test("preparation editor writes notices through injected composition root accessor", () => {
  const prep = { shapes: [], producers: [], workbenches: [], skills: [] };
  const state = { preparation: { view: { skillInventory: { instances: [] } } } };
  const { feature, notices } = createFeature(state, { render: () => { /* notice written before render */ } });
  const editor = { producers: [], workbenches: [] };
  const wrap = feature.prepEditorManagers({ slotIndex: 0 }, editor, { world: null }, "resources");
  assert.equal(wrap.tag, "div");
  assert.deepEqual(notices, []);
});
