import test from "node:test";
import assert from "node:assert/strict";
import { createPreparationEditor } from "../../src/AtbDuel.Host/wwwroot/js/features/preparation-editor.js";
import { prepOrderLiquid, prepSkillOrdersWire } from "../../src/AtbDuel.Host/wwwroot/js/features/preparation.js";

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

test("order requirement liquids are canonicalized across numeric and named projections", () => {
  assert.equal(prepOrderLiquid(0), "Empty");
  assert.equal(prepOrderLiquid(1), "Yin");
  assert.equal(prepOrderLiquid(2), "Yang");
  assert.equal(prepOrderLiquid("Empty"), "Empty");
  const wire = prepSkillOrdersWire({
    orders: [{ id: "o1", enabled: true, requirements: [{ shape: { value: "wood" }, liquid: 0, count: 2 }] }],
  });
  assert.equal(wire[0].requirements[0].liquid, "Empty");
});

test("order requirement selects disable duplicate shape+liquid combinations within the same order", () => {
  const prep = {
    shapes: [{ id: "wood", name: "木" }, { id: "fire", name: "火" }],
    skills: [],
    weapons: [],
  };
  const skill = {
    instanceId: "sk-1",
    definitionId: "sk_bow",
    name: "万箭齐发",
    kind: "Weapon",
    orders: [{
      id: "order-1",
      enabled: true,
      totalJars: 4,
      requirements: [
        { shape: { value: "wood" }, liquid: "Yin", count: 1 },
        { shape: { value: "wood" }, liquid: "Empty", count: 2 },
      ],
    }],
  };
  prep.view = { skillInventory: { instances: [skill] } };
  const state = { preparation: prep.view, characterCollection: {} };
  const { feature } = createFeature(state);
  const section = feature.prepSkillEquipmentEditor(prep, { characterSkillInstanceIds: [], currentWeaponSkillInstanceIds: [], reserveWeaponSkillInstanceIds: [] }, { skillSlotCapacity: 1 });
  const selects = [];
  const collect = item => {
    if (item.tag === "select") selects.push(item);
    for (const child of item.children ?? []) collect(child);
  };
  collect(section);
  const liquidSelects = selects.filter(select => (select.children ?? []).some(option => option.value === "Empty"));
  assert.equal(liquidSelects.length, 2);
  // 木阴 行的「空罐」与 木空 行的「阴液」都必须禁用，防止重复组合提交。
  assert.ok(liquidSelects.some(select => select.children.find(option => option.value === "Empty")?.disabled === true));
  assert.ok(liquidSelects.some(select => select.children.find(option => option.value === "Yin")?.disabled === true));
});
