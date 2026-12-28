import test from "node:test";
import assert from "node:assert/strict";
import { createCharacterCollection } from "../../src/AtbDuel.Host/wwwroot/js/features/character-collection.js";

function node(tag, className = "", text = "") {
  return {
    tag,
    className,
    textContent: String(text),
    children: [],
    dataset: {},
    listeners: {},
    appendChild(child) { this.children.push(child); return child; },
    setAttribute(key, value) { this[key] = value; },
    addEventListener(type, handler) {
      (this.listeners[type] = this.listeners[type] ?? []).push(handler);
    },
    async click() {
      for (const handler of this.listeners.click ?? []) await handler();
    },
  };
}

globalThis.document = {
  createElement: tag => node(tag),
  createTextNode: text => ({ textContent: String(text) }),
};
globalThis.Option = class {
  constructor(text, value) { this.textContent = String(text); this.value = String(value); }
};

function textOf(node) {
  return [node.textContent ?? "", ...(node.children ?? []).map(textOf)].join(" ");
}

function createFeature(state, options = {}) {
  const prepEditing = options.prepEditing ?? {};
  const requests = [];
  const appliedStates = [];
  let notice = "";
  const feature = createCharacterCollection({
    getState: () => state,
    isBusy: () => false,
    setBusy: () => {},
    setState: (next) => { appliedStates.push(next); },
    getPrepNotice: () => notice,
    setPrepNotice: (value) => { notice = value; },
    render: () => {},
    requestJson: async (endpoint, payload) => {
      requests.push({ endpoint, payload });
      return options.response ?? {};
    },
    API: options.API ?? {
      deleteWeaponInstance: "collection/weapon/delete",
      deleteArmorInstance: "collection/armor/delete",
    },
    ui: { get prepEditing() { return prepEditing; } },
    isPublicView: () => false,
    describeDamagePanel: () => "物 4",
    prepShapeName: (prep, shape) => shape?.name ?? "",
    prepShapeId: shape => (typeof shape === "string" ? shape : shape?.value ?? ""),
    prepLiquidName: String,
    prepChannelName: String,
    prepCategoryText: (prep, id) => id,
    prepSkillLevelsText: () => "",
    prepRequirementText: () => "",
    sideName: value => value,
  });
  feature.requests = requests;
  feature.appliedStates = appliedStates;
  feature.notice = () => notice;
  return feature;
}

function collectNodes(root, found = []) {
  found.push(root);
  for (const child of root.children ?? []) collectNodes(child, found);
  return found;
}

function deleteButtonIn(root, sectionKeyword) {
  const section = collectNodes(root).find(node =>
    node.className === "loadout-section" && textOf(node).includes(sectionKeyword));
  assert.ok(section, "找不到库存分区：" + sectionKeyword);
  const button = collectNodes(section).find(node => node.tag === "button" && node.textContent === "删除");
  assert.ok(button, "库存分区里没有删除按钮：" + sectionKeyword);
  return button;
}

const WEAPON_DEFINITION = {
  id: "w-blade", name: "长剑", category: "Blade", hitCount: 1, range: 1,
  targetMode: "Single", tickModifier: 0, attackKind: "Physical",
  damagePanel: [], physicalCoefficientBasisPoints: 10000, magicCoefficientBasisPoints: 0,
};

function prepWith(draftSlots) {
  return {
    roles: [], skills: [], weapons: [WEAPON_DEFINITION], armors: [],
    view: { revision: 7, draftSlots },
  };
}

test("character collection projects read-only prototype and explicit absent composition", () => {
  const prep = { roles: [{ id: "c01", name: "侠客", persona: "行侠", maxHp: 20, baseTick: 10, physicalAttack: 3 }], skills: [], weapons: [], armors: [] };
  const state = { characterCollection: { characters: [], weapons: [], armors: [] } };
  const feature = createFeature(state);
  const card = feature.buildPrototypeCard(prep, prep.roles[0], null, "");
  const cardText = textOf(card);
  assert.match(cardText, /只读原型 · 侠客/);
  assert.match(cardText, /未启用资源域/);
  assert.match(cardText, /模板只读/);

  const panel = feature.buildCharacterCollectionPanel(prep);
  const panelText = textOf(panel);
  assert.match(panelText, /当前玩家的角色库为空/);
  assert.match(panelText, /武器库存为空/);
  assert.match(panelText, /防具库存为空/);
});

test("character collection surfaces archive read-only protection instead of offering writes", () => {
  const prep = { roles: [], skills: [], weapons: [], armors: [] };
  const state = { characterCollection: { owner: "Player0", characters: [], weapons: [], armors: [], archiveWarning: "存档损坏" } };
  const panel = createFeature(state).buildCharacterCollectionPanel(prep);
  assert.match(textOf(panel), /个体库存存档已进入只读保护：存档损坏/);
});
test("库存删除按钮把准备草稿槽中的武器个体视为占用", async () => {
  const prep = prepWith([{ slotIndex: 0, characterInstanceId: "char-1", roleId: "c01", currentWeaponInstanceId: "weapon:draft" }]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [],
      weapons: [{ instanceId: "weapon:draft", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 }],
      armors: [],
    },
  };
  const feature = createFeature(state);
  const panel = feature.buildCharacterCollectionPanel(prep);
  const remove = deleteButtonIn(panel, "武器个体库存");
  assert.equal(remove.disabled, true);
  assert.match(textOf(panel), /准备草稿槽/);
  await remove.click();
  assert.deepEqual(feature.requests, []);
});

test("库存删除按钮把尚未保存的编辑槽位中的武器个体视为占用", async () => {
  const prep = prepWith([]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [],
      weapons: [{ instanceId: "weapon:editing", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 }],
      armors: [],
    },
  };
  const feature = createFeature(state, { prepEditing: { 0: { currentWeaponInstanceId: "weapon:editing" } } });
  const panel = feature.buildCharacterCollectionPanel(prep);
  const remove = deleteButtonIn(panel, "武器个体库存");
  assert.equal(remove.disabled, true);
  assert.match(textOf(panel), /尚未保存的编辑槽位/);
  await remove.click();
  assert.deepEqual(feature.requests, []);
});

test("库存删除按钮把准备草稿槽中的防具个体视为占用", async () => {
  const prep = prepWith([{ slotIndex: 0, characterInstanceId: "char-1", roleId: "c01", armorInstanceIds: ["armor:draft"] }]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [],
      weapons: [],
      armors: [{ instanceId: "armor:draft", name: "皮甲", definitionId: "a-leather" }],
    },
  };
  const feature = createFeature(state);
  const panel = feature.buildCharacterCollectionPanel(prep);
  const remove = deleteButtonIn(panel, "防具个体库存");
  assert.equal(remove.disabled, true);
  assert.match(textOf(panel), /准备草稿槽/);
  await remove.click();
  assert.deepEqual(feature.requests, []);
});

test("没有引用的武器与防具个体仍可从库存删除", async () => {
  const prep = prepWith([]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [{ characterInstanceId: "char-1", name: "侠客", roleId: "c01", roleName: "侠客", loadout: null }],
      weapons: [{ instanceId: "weapon:free", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 }],
      armors: [{ instanceId: "armor:free", name: "皮甲", definitionId: "a-leather" }],
    },
  };
  const feature = createFeature(state);
  const panel = feature.buildCharacterCollectionPanel(prep);
  const removeWeapon = deleteButtonIn(panel, "武器个体库存");
  const removeArmor = deleteButtonIn(panel, "防具个体库存");
  assert.equal(removeWeapon.disabled, false);
  assert.equal(removeArmor.disabled, false);
  await removeWeapon.click();
  await removeArmor.click();
  assert.deepEqual(feature.requests.map(request => [request.endpoint, request.payload.weaponInstanceId ?? request.payload.armorInstanceId]), [
    ["collection/weapon/delete", "weapon:free"],
    ["collection/armor/delete", "armor:free"],
  ]);
});

test("已保存角色组成仍然占用武器与防具个体", async () => {
  const prep = prepWith([]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [{
        characterInstanceId: "char-1", name: "侠客", roleId: "c01", roleName: "侠客",
        loadout: { currentWeaponInstanceId: "weapon:saved", reserveWeaponInstanceId: "weapon:free", armorInstanceIds: ["armor:saved"] },
      }],
      weapons: [
        { instanceId: "weapon:saved", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 },
        { instanceId: "weapon:free", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 },
      ],
      armors: [
        { instanceId: "armor:saved", name: "皮甲", definitionId: "a-leather" },
        { instanceId: "armor:free", name: "皮甲", definitionId: "a-leather" },
      ],
    },
  };
  const feature = createFeature(state);
  const panel = feature.buildCharacterCollectionPanel(prep);
  const removeWeapon = deleteButtonIn(panel, "武器个体库存");
  const removeArmor = deleteButtonIn(panel, "防具个体库存");
  assert.equal(removeWeapon.disabled, true);
  assert.equal(removeArmor.disabled, true);
  await removeWeapon.click();
  await removeArmor.click();
  assert.deepEqual(feature.requests, []);
});

test("写命令被拒绝时界面采用返回的最新投影并说明拒绝原因", async () => {
  const prep = prepWith([]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [],
      weapons: [{ instanceId: "weapon:free", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 }],
      armors: [],
    },
  };
  const latest = { characterCollection: { owner: "Player0", characters: [], weapons: [], armors: [] } };
  const feature = createFeature(state, { response: { accepted: false, reject: "StaleRevision", state: latest } });
  const panel = feature.buildCharacterCollectionPanel(prep);
  const remove = deleteButtonIn(panel, "武器个体库存");
  await remove.click();
  assert.equal(feature.appliedStates.length, 1);
  assert.deepEqual(feature.appliedStates[0], latest);
  assert.match(feature.notice(), /未接受/);
  assert.match(feature.notice(), /StaleRevision/);
});

test("写命令被接受时界面采用最新投影并提示成功", async () => {
  const prep = prepWith([]);
  const state = {
    characterCollection: {
      owner: "Player0",
      characters: [],
      weapons: [{ instanceId: "weapon:free", name: "长剑", definitionId: "w-blade", category: "Blade", skillSlotCapacity: 1 }],
      armors: [],
    },
  };
  const latest = { characterCollection: { owner: "Player0", characters: [], weapons: [], armors: [] } };
  const feature = createFeature(state, { response: { accepted: true, reject: null, state: latest } });
  const panel = feature.buildCharacterCollectionPanel(prep);
  const remove = deleteButtonIn(panel, "武器个体库存");
  await remove.click();
  assert.equal(feature.appliedStates.length, 1);
  assert.deepEqual(feature.appliedStates[0], latest);
  assert.match(feature.notice(), /已从当前玩家库存删除/);
});
