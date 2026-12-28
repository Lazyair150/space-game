// Player character collection panel: owned individuals, prototype details, and equipment inventories.
import { el, button } from "../core/dom.js";
import { absentBox, prepNumber, prepSelect, prepExclusiveSkillsForRole, prepExclusiveRoleNames, prepExclusiveSkillRoles, prepSeatSkillInventory, prepWeaponDefinition } from "./preparation.js";
import { writeRejectText } from "../core/host-api.js";

export function createCharacterCollection(dependencies) {
  const { getState, isBusy, setBusy, setState, getPrepNotice, setPrepNotice, render, requestJson, API, isPublicView, prepShapeName, prepShapeId, prepLiquidName, prepChannelName, prepCategoryText, prepSkillLevelsText, prepRequirementText, describeDamagePanel, sideName, ui } = dependencies;
  const prepNoticeSlot = { get value() { return getPrepNotice(); }, set value(next) { setPrepNotice(next); } };
  const busySlot = { get value() { return isBusy(); }, set value(next) { setBusy(next); } };

  // 写命令统一契约：服务端返回 {accepted, reject, state}。
  // 先把最新投影写回状态，再由调用方按接受/拒绝给出提示；
  // 拒绝（尤其是修订过期）也带着最新状态，界面不会停留在过期数据上。
  async function writeCommand(url, body) {
    const result = await requestJson(url, body);
    if (result?.state) setState(result.state);
    return result;
  }

// 武器与防具的「占用」有三处来源：角色已保存的组成、当前准备阶段已保存的草稿槽，
// 以及正在编辑但尚未「保存此槽位」的临时态。任何一处引用都算在用，删除入口必须
// 被禁用，否则草稿与编辑器会指向已被删除的实例，保存时才失败。
// 编辑临时态从组合根提供的 ui 活绑定读取，不在本模块另存一份副本。
function weaponReferencesInUse(prep, characters) {
  const references = new Set();
  for (const character of characters ?? []) {
    const loadout = character?.loadout;
    if (!loadout) continue;
    if (loadout.currentWeaponInstanceId) references.add(loadout.currentWeaponInstanceId);
    if (loadout.reserveWeaponInstanceId) references.add(loadout.reserveWeaponInstanceId);
  }
  for (const slot of prep?.view?.draftSlots ?? []) {
    const current = slot?.currentWeaponInstanceId ?? slot?.CurrentWeaponInstanceId;
    const reserve = slot?.reserveWeaponInstanceId ?? slot?.ReserveWeaponInstanceId;
    if (current) references.add(current);
    if (reserve) references.add(reserve);
  }
  for (const editor of Object.values(ui?.prepEditing ?? {})) {
    if (!editor) continue;
    if (editor.currentWeaponInstanceId) references.add(editor.currentWeaponInstanceId);
    if (editor.reserveWeaponInstanceId) references.add(editor.reserveWeaponInstanceId);
  }
  return references;
}

function armorReferencesInUse(prep, characters) {
  const references = new Set();
  for (const character of characters ?? []) {
    for (const id of character?.loadout?.armorInstanceIds ?? []) references.add(id);
  }
  for (const slot of prep?.view?.draftSlots ?? []) {
    for (const id of slot?.armorInstanceIds ?? slot?.ArmorInstanceIds ?? []) references.add(id);
  }
  for (const editor of Object.values(ui?.prepEditing ?? {})) {
    for (const id of editor?.armorInstanceIds ?? []) references.add(id);
  }
  return references;
}

function buildPrototypeCard(prep, role, characterInstanceId, name) {
  const box = el("section", "prototype-card");
  box.appendChild(el("strong", "", `只读原型 · ${name || role.name}`));
  box.appendChild(el("div", "loadout-sub", `个体 ID：${characterInstanceId || "未创建/未选择"} · 模板 ID：${role.id} · ${role.name}`));
  box.appendChild(el("div", "loadout-sub", `角色介绍（Persona）：${role.persona || "—"}`));
  box.appendChild(el("div", "loadout-sub", `允许使用的武器类型：${(role.weaponCategories ?? []).map((id) => prepCategoryText(prep, id)).join("、") || "未配置（只能徒手）"}`));
  box.appendChild(el("div", "loadout-sub", `基础属性：生命上限 ${role.maxHp} · 基础节拍 ${role.baseTick} · 物理攻击 ${role.physicalAttack ?? 0} · 魔法攻击 ${role.magicAttack ?? 0} · 角色技能槽容量 ${role.skillSlotCapacity ?? 0}`));
  const exclusiveSkills = prepExclusiveSkillsForRole(prep, role);
  box.appendChild(el("div", "loadout-sub", exclusiveSkills.length
    ? `技能定义标签：${exclusiveSkills.map((skill) => `${skill.name}（${skill.id}）`).join("、")}（标签仅供参考，不限制安装）`
    : "技能定义未标注专属角色标签。"));
  if (role.world) {
    box.appendChild(el("div", "loadout-sub", `资源域原型：形状 ${prepShapeName(prep, role.world.shape)} · 液性 ${prepLiquidName(role.liquid ?? role.world.liquid)} · 资源区初始容量 ${role.world.resourceZoneInitialCapacity ?? "—"}`));
  } else {
    box.appendChild(absentBox("未启用资源域：该角色模板没有资源系统。"));
  }
  box.appendChild(el("div", "loadout-sub", "模板只读；角色个体通过独立装配关系引用武器、防具和技能实例。"));
  return box;
}

function buildCharacterProfile(prep, profile) {
  const state = getState();
  const { role, characterInstanceId, name, loadout } = profile;
  if (!role) return el("div", "loadout-empty", "未选择角色模板，无法展示角色档案。");
  const inventory = prepSeatSkillInventory(prep);
  const box = el("div", "character-profile");
  box.appendChild(buildPrototypeCard(prep, role, characterInstanceId, name));

  const world = role.world ?? {};
  const resource = el("section", "loadout-item");
  resource.appendChild(el("strong", "", "组成关系 · 生产器与工作台"));
  if (role.world) {
    resource.appendChild(el("div", "loadout-sub", `资源域原型：形状 ${prepShapeName(prep, world.shape)} · 液性 ${prepLiquidName(role.liquid ?? world.liquid)} · 资源区初始容量 ${world.resourceZoneInitialCapacity ?? "—"}`));
  } else {
    resource.appendChild(absentBox("当前角色没有资源域；已保存的生产器和工作台配置仍然属于角色个体，但当前不能执行资源操作。"));
  }
  const producerEntries = (loadout?.producers ?? []).map((item) => ({ enabled: item.enabled !== false, def: item.definition ?? item })).filter((item) => item.def);
  resource.appendChild(el("div", "loadout-sub", `生产器（${producerEntries.length}）：`));
  if (!producerEntries.length) resource.appendChild(absentBox("空生产器组成：无资源产出。"));
  for (const entry of producerEntries) {
    const p = entry.def;
    const product = p.outputKind === "EmptyJar" ? `空罐 ${p.shape ? prepShapeName(prep, p.shape) : "?"}` : p.outputKind === "Liquid" ? `散装液 ${prepLiquidName(p.liquid)}` : `预装罐 ${p.shape ? prepShapeName(prep, p.shape) : "?"}·${prepLiquidName(p.liquid)}`;
    resource.appendChild(el("div", "loadout-sub", `· ${p.definitionId} · ${entry.enabled ? "启用" : "停用"} · 周期 ${p.intervalTicks} tick · 每周期 ${p.amountPerCycle} · 缓冲 ${p.bufferCapacity} · 产出 ${product}`));
  }
  const benchEntries = (loadout?.workbenches ?? []).map((item) => ({ enabled: item.enabled !== false, def: item.definition ?? item })).filter((item) => item.def);
  resource.appendChild(el("div", "loadout-sub", `工作台（${benchEntries.length}）：`));
  if (!benchEntries.length) resource.appendChild(absentBox("空工作台组成：无罐成形/处理能力。"));
  for (const entry of benchEntries) {
    const w = entry.def;
    resource.appendChild(el("div", "loadout-sub", `· ${w.definitionId} · ${entry.enabled ? "启用" : "停用"} · 槽位 ${w.slot === "Secondary" || w.slot === 1 ? "副" : "主"} · 罐容量 ${w.jarCapacity} · 液容量 ${w.liquidCapacity} · 主形状 [${(w.mainShapes ?? []).map((x) => prepShapeName(prep, x)).join("、")}] · 额外形状 [${(w.extraShapes ?? []).map((x) => prepShapeName(prep, x)).join("、") || "无"}] · 可接受液 [${(w.acceptedLiquids ?? []).map((x) => prepLiquidName(x)).join("、") || "无"}] · 存液 ${prepLiquidName(w.storedLiquidType ?? "未设置")} ${w.storedLiquidCount ?? 0}`));
  }
  box.appendChild(resource);

  const weapons = el("section", "loadout-item");
  weapons.appendChild(el("strong", "", "已装备武器"));
  const weaponEntries = [
    { title: "当前武器", id: loadout?.currentWeaponId, instanceId: loadout?.currentWeaponInstanceId || "保存后生成/未保存", skillIds: loadout?.currentWeaponSkillInstanceIds ?? [] },
    { title: "备用武器（保留，切换后可用）", id: loadout?.reserveWeaponId, instanceId: loadout?.reserveWeaponInstanceId || "保存后生成/未保存", skillIds: loadout?.reserveWeaponSkillInstanceIds ?? [] },
  ];
  for (const entry of weaponEntries) {
    const weapon = prepWeaponDefinition(prep, entry.id);
    if (!weapon) {
      weapons.appendChild(absentBox(`${entry.title}：${entry.title === "当前武器" ? "徒手（空武器槽，合法）" : "无备用武器（空组成，合法）"}`));
      continue;
    }
    weapons.appendChild(el("div", "loadout-sub", `${entry.title}：${weapon.name}（${weapon.id}） · 武器个体 ${entry.instanceId}`));
    const wpanel = describeDamagePanel(weapon);
    const wkind = weapon.attackKind === "Magic" ? "魔法" : "物理";
    weapons.appendChild(el("div", "loadout-sub", `  属性：${wkind} · 面板 ${wpanel} · 系数 k ${((weapon.attackKind === "Magic" ? weapon.magicCoefficientBasisPoints : weapon.physicalCoefficientBasisPoints) ?? 0) / 10000} · 段数 ${weapon.hitCount} · 射程 ${weapon.range} · 目标模式 ${weapon.targetMode} · 节拍修正 ${weapon.tickModifier >= 0 ? "+" : ""}${weapon.tickModifier} · 技能槽容量 ${weapon.skillSlotCapacity ?? 0}`));
    weapons.appendChild(el("div", "loadout-sub", `  已安装武器技能：${entry.skillIds.length ? entry.skillIds.join("、") : "无（空槽）"}`));
  }
  box.appendChild(weapons);

  const armorSection = el("section", "loadout-item");
  armorSection.appendChild(el("strong", "", "已装备防具与承伤池"));
  const armorIds = loadout?.armorInstanceIds ?? [];
  const arms = armorIds.map((id) => (state.characterCollection?.armors ?? []).find((item) => item.instanceId === id)).filter(Boolean);
  if (!arms.length) armorSection.appendChild(absentBox("徒甲：0 甲池 / 7 通道 10000 基线（合法）"));
  for (const armor of arms) {
    const profile = armor.profile ?? {};
    const res = (profile.channelResistances ?? []).map((entry) => `${prepChannelName(entry.channel)} +${(entry.bonusBasisPoints / 100).toFixed(0)}%`).join("、") || "无";
    armorSection.appendChild(el("div", "loadout-sub", `· ${profile.name ?? armor.name}（${armor.instanceId}） · 物理甲 ${profile.physicalArmor ?? 0} · 魔法甲 ${profile.magicArmor ?? 0} · 抗性加成 ${res}`));
  }
  box.appendChild(armorSection);

  const skills = el("section", "loadout-item");
  skills.appendChild(el("strong", "", "技能槽与订单配置"));
  const groups = [
    { label: "角色技能槽", kind: "Character", capacity: role.skillSlotCapacity ?? 0, ids: loadout?.characterSkillInstanceIds ?? [] },
    { label: "当前武器技能槽", kind: "Weapon", capacity: prepWeaponDefinition(prep, loadout?.currentWeaponId)?.skillSlotCapacity ?? 0, ids: loadout?.currentWeaponSkillInstanceIds ?? [] },
    { label: "备用武器技能槽", kind: "Weapon", capacity: prepWeaponDefinition(prep, loadout?.reserveWeaponId)?.skillSlotCapacity ?? 0, ids: loadout?.reserveWeaponSkillInstanceIds ?? [] },
  ];
  const shown = new Set();
  for (const group of groups) {
    skills.appendChild(el("div", "loadout-sub", `${group.label}（${group.ids.length}/${group.capacity}）：${group.ids.length ? "" : "空槽"}`));
    for (const id of group.ids) {
      const instance = inventory.find((item) => item.instanceId === id);
      if (!instance) {
        skills.appendChild(el("div", "loadout-empty", `· ${id}（未在当前技能库存中找到）`));
        continue;
      }
      if (shown.has(id)) continue;
      shown.add(id);
      const definition = instance.definition ?? (prep.skills ?? []).find((item) => item.id === instance.definitionId);
      const exclusiveRoleIds = prepExclusiveSkillRoles(prep, instance.definitionId);
      skills.appendChild(el("div", "loadout-sub", `· ${instance.name}（${instance.kind === "Character" ? "角色技能" : "武器技能"}${exclusiveRoleIds.length ? ` · 定义标签 ${prepExclusiveRoleNames(prep, exclusiveRoleIds).join("、")}（不限制安装）` : ""}）`));
      const skillIdentity = el("details", "detail-disclosure");
      skillIdentity.appendChild(el("summary", "", "查看技能实例身份"));
      skillIdentity.appendChild(el("div", "loadout-detail", `实例 ID：${instance.instanceId}`));
      skillIdentity.appendChild(el("div", "loadout-detail", `模板 ID：${instance.definitionId}`));
      skills.appendChild(skillIdentity);
      skills.appendChild(el("div", "loadout-sub", `等级效果：${prepSkillLevelsText(definition)}`));
      const orders = instance.orders ?? [];
      if (!orders.length) skills.appendChild(el("div", "loadout-empty", "  订单槽：空（未配置订单，不触发技能）"));
      else for (const order of orders) {
        const orderText = `${order.id}${order.enabled === false ? "（已停用）" : ""} · 需求 [${(order.requirements ?? []).map((req) => prepRequirementText(prep, req)).join("，")}] · 合计 ${order.totalJars} Jar · ${order.resolvedLevel > 0 ? `触发 Lv.${order.resolvedLevel}` : "未达 Lv.1 门槛"}`;
        skills.appendChild(el("div", "loadout-sub", `  订单槽：${orderText}`));
      }
    }
  }
  const installedIds = new Set(groups.flatMap((group) => group.ids));
  const uninstalled = inventory.filter((item) => !installedIds.has(item.instanceId));
  skills.appendChild(el("div", "loadout-sub", `未安装技能个体 ${uninstalled.length} 个`));
  if (uninstalled.length) {
    const uninstalledDetails = el("details", "detail-disclosure");
    uninstalledDetails.appendChild(el("summary", "", "查看未安装技能个体"));
    for (const item of uninstalled) {
      const itemRoles = prepExclusiveSkillRoles(prep, item.definitionId);
      uninstalledDetails.appendChild(el("div", "loadout-detail", `${item.name} · 实例 ID：${item.instanceId} · 模板 ID：${item.definitionId}${itemRoles.length ? " · 定义标签：" + prepExclusiveRoleNames(prep, itemRoles).join("、") + "（信息，不限制安装）" : ""}`));
    }
    skills.appendChild(uninstalledDetails);
  }
  box.appendChild(skills);
  return box;
}

function buildCharacterInstanceProfileEditor(prep, character, role, deployed) {
  const profile = character.profile ?? {
    maxHp: role.maxHp,
    baseTick: role.baseTick,
    weaponCategories: [...(role.weaponCategories ?? [])],
    skillSlotCapacity: role.skillSlotCapacity ?? 0,
    physicalAttack: role.physicalAttack ?? 0,
    magicAttack: role.magicAttack ?? 0,
    resourceWorld: role.world ? {
      shapeId: prepShapeId(role.world.shape),
      liquid: role.world.liquid ?? role.liquid ?? "Yin",
      resourceZoneInitialCapacity: role.world.resourceZoneInitialCapacity ?? 0,
      jarStocks: [],
    } : null,
  };
  const editor = el("details", "detail-disclosure character-instance-profile-editor");
  editor.appendChild(el("summary", "", "编辑角色本体属性"));
  editor.appendChild(el("div", "loadout-sub", "以下数值属于这个角色个体，不会修改共享角色原型。装备和技能带来的修正会在组合计算中另行处理。"));

  const fields = el("div", "character-create-fields");
  const numberInput = (label, value, min = 0) => {
    const wrapper = el("label", "field-label", label);
    const input = document.createElement("input");
    input.type = "number";
    input.step = "1";
    input.min = String(min);
    input.value = String(value ?? 0);
    wrapper.appendChild(input);
    fields.appendChild(wrapper);
    return input;
  };
  const maxHp = numberInput("基础生命值", profile.maxHp, 1);
  const baseTick = numberInput("基础行动读条（BaseTick）", profile.baseTick, 1);
  const physicalAttack = numberInput("基础物理攻击", profile.physicalAttack, 0);
  const magicAttack = numberInput("基础魔法攻击", profile.magicAttack, 0);
  const skillSlotCapacity = numberInput("角色技能槽容量", profile.skillSlotCapacity, 0);
  editor.appendChild(fields);

  const categorySection = el("section", "loadout-item");
  categorySection.appendChild(el("strong", "", "允许使用的武器类型"));
  categorySection.appendChild(el("div", "loadout-sub", "这是角色个体的装备约束。未勾选的类型不会出现在装备候选中，Authority 也会拒绝不兼容的提交。"));
  const selectedCategories = new Set(profile.weaponCategories ?? []);
  const categoryGrid = el("div", "character-create-fields");
  const categoryInputs = [];
  for (const category of prep.weaponCategories ?? []) {
    const label = el("label", "field-label");
    const input = document.createElement("input");
    input.type = "checkbox";
    input.checked = selectedCategories.has(category.id);
    label.appendChild(input);
    label.appendChild(document.createTextNode(" " + category.name + "（" + category.id + "）"));
    categoryGrid.appendChild(label);
    categoryInputs.push({ id: category.id, input });
  }
  categorySection.appendChild(categoryGrid);
  editor.appendChild(categorySection);

  let resourceWorld = null;
  let jarStockInputs = [];
  if (role.world) {
    const resourceSection = el("section", "loadout-item");
    resourceSection.appendChild(el("strong", "", "个体资源区 · 阴阳与五行 JAR"));
    const currentWorld = profile.resourceWorld ?? {
      shapeId: prepShapeId(role.world.shape),
      liquid: role.world.liquid ?? role.liquid ?? "Yin",
      resourceZoneInitialCapacity: role.world.resourceZoneInitialCapacity ?? 0,
      jarStocks: [],
    };
    const enableLabel = el("label", "field-label", "启用个体资源区");
    const enableWorld = document.createElement("input");
    enableWorld.type = "checkbox";
    enableWorld.checked = profile.resourceWorld !== null;
    enableLabel.appendChild(enableWorld);
    resourceSection.appendChild(enableLabel);

    const worldFields = el("div", "character-create-fields");
    const shapeLabel = el("label", "field-label", "JAR 五行形状");
    const shapeSelect = document.createElement("select");
    for (const shape of prep.shapes ?? []) {
      const option = document.createElement("option");
      option.value = shape.id;
      option.textContent = shape.name + "（" + shape.id + "）";
      shapeSelect.appendChild(option);
    }
    shapeSelect.value = prepShapeId(currentWorld.shapeId);
    shapeLabel.appendChild(shapeSelect);
    worldFields.appendChild(shapeLabel);

    const liquidLabel = el("label", "field-label", "阴阳液性");
    const liquidSelect = document.createElement("select");
    for (const [value, labelText] of [["Yin", "阴液"], ["Yang", "阳液"]]) {
      const option = document.createElement("option");
      option.value = value;
      option.textContent = labelText;
      liquidSelect.appendChild(option);
    }
    liquidSelect.value = currentWorld.liquid === 1 ? "Yin" : currentWorld.liquid === 2 ? "Yang" : currentWorld.liquid;
    liquidLabel.appendChild(liquidSelect);
    worldFields.appendChild(liquidLabel);

    const capacityLabel = el("label", "field-label", "资源区初始容量");
    const capacityInput = document.createElement("input");
    capacityInput.type = "number";
    capacityInput.step = "1";
    capacityInput.min = "0";
    capacityInput.value = String(currentWorld.resourceZoneInitialCapacity ?? 0);
    capacityLabel.appendChild(capacityInput);
    worldFields.appendChild(capacityLabel);

    const stockSection = el("section", "loadout-item");
    stockSection.appendChild(el("strong", "", "五种 JAR 初始库存"));
    stockSection.appendChild(el("div", "loadout-sub", "分别设置木、火、土、金、水 JAR 的阴液、阳液和空罐数量。总数不得超过资源区初始容量；0 项不会写入库存。"));
    const stockGrid = el("div", "character-create-fields");
    const existingStocks = new Map((currentWorld.jarStocks ?? []).map(stock => [
      stock.shapeId + "|" + stock.liquid, stock.count,
    ]));
    jarStockInputs = [];
    for (const shape of prep.shapes ?? []) {
      for (const [liquid, liquidName] of [["Yin", "阴液"], ["Yang", "阳液"], ["Empty", "空罐"]]) {
        const wrapper = el("label", "field-label", shape.name + " JAR · " + liquidName);
        const input = document.createElement("input");
        input.type = "number";
        input.step = "1";
        input.min = "0";
        input.dataset.jarShapeId = shape.id;
        input.dataset.jarLiquid = liquid;
        input.value = String(existingStocks.get(shape.id + "|" + liquid) ?? 0);
        wrapper.appendChild(input);
        stockGrid.appendChild(wrapper);
        jarStockInputs.push({ shapeId: shape.id, liquid, input });
      }
    }
    stockSection.appendChild(stockGrid);
    worldFields.appendChild(stockSection);
    resourceSection.appendChild(worldFields);
    const syncWorld = () => { worldFields.hidden = !enableWorld.checked; };
    enableWorld.addEventListener("change", syncWorld);
    syncWorld();
    editor.appendChild(resourceSection);
    resourceWorld = () => enableWorld.checked ? {
      shapeId: shapeSelect.value,
      liquid: liquidSelect.value,
      resourceZoneInitialCapacity: Number(capacityInput.value),
      jarStocks: jarStockInputs
        .filter(item => Number(item.input.value) > 0)
        .map(item => ({
          shapeId: item.shapeId,
          liquid: item.liquid,
          count: Number(item.input.value),
        })),
    } : null;
  } else {
    editor.appendChild(absentBox("该角色原型没有资源域构造定义；当前保留无资源域状态，不能在个体编辑中凭空创建生产器/工作台体系。"));
  }

  const save = button(deployed ? "先从阵容中撤下角色再编辑" : "保存角色个体属性", async () => {
    if (busySlot.value || deployed) return;
    const numericValues = [maxHp, baseTick, physicalAttack, magicAttack, skillSlotCapacity].map(input => Number(input.value));
    if (numericValues.some(value => !Number.isInteger(value) || !Number.isFinite(value))) {
      prepNoticeSlot.value = "角色属性必须填写整数。";
      render();
      return;
    }
    const nextProfile = {
      maxHp: numericValues[0],
      baseTick: numericValues[1],
      physicalAttack: numericValues[2],
      magicAttack: numericValues[3],
      skillSlotCapacity: numericValues[4],
      weaponCategories: categoryInputs.filter(item => item.input.checked).map(item => item.id),
      resourceWorld: resourceWorld ? resourceWorld() : null,
    };
    if (nextProfile.resourceWorld
      && (!Number.isInteger(nextProfile.resourceWorld.resourceZoneInitialCapacity)
        || nextProfile.resourceWorld.resourceZoneInitialCapacity < 0)) {
      prepNoticeSlot.value = "资源区容量必须是大于或等于 0 的整数。";
      render();
      return;
    }
    if (nextProfile.resourceWorld) {
      const invalidStockInput = jarStockInputs.some(({ input }) => {
        const value = input.value.trim() === "" ? 0 : Number(input.value);
        return !Number.isInteger(value) || value < 0;
      });
      const totalJars = jarStockInputs.reduce((sum, { input }) =>
        sum + (input.value.trim() === "" ? 0 : Number(input.value)), 0);
      if (invalidStockInput || totalJars > nextProfile.resourceWorld.resourceZoneInitialCapacity) {
        prepNoticeSlot.value = "五种 JAR 的初始库存必须填写非负整数，且总数不能超过资源区初始容量。";
        render();
        return;
      }
    }
    try {
      busySlot.value = true;
      const result = await writeCommand(API.updateCharacterProfile, {
        revision: prep.view.revision,
        characterInstanceId: character.characterInstanceId,
        profile: nextProfile,
      });
      prepNoticeSlot.value = result.accepted === false
        ? "保存角色个体属性未接受：" + writeRejectText(result.reject)
        : "角色个体属性已保存；共享原型未被修改。";
    } catch (error) {
      prepNoticeSlot.value = "保存角色个体属性失败：" + error.message;
    } finally {
      busySlot.value = false;
      render();
    }
  }, "order");
  save.disabled = busySlot.value || deployed || isPublicView() || !!getState()?.characterCollection?.archiveWarning;
  editor.appendChild(save);
  editor.appendChild(el("div", "loadout-sub", deployed
    ? "角色正在本场阵容中，先清除部署关系再修改本体属性。"
    : "行动读条的最终有效值还会叠加当前武器的 TickModifier；这里仅编辑角色本体 BaseTick。"));
  return editor;
}

function buildCharacterCollectionPanel(prep) {
  const state = getState();
  const panel = el("section", "character-collection-panel");
  const heading = el("div", "prep-workbench-description",
    "角色个体跨对局保留，创建时从只读原型复制初始属性；角色、武器、防具、技能各自拥有独立身份，角色只通过装配关系引用其他个体。先编辑角色本体属性，再选择装配和部署；缺席仍是合法状态。");
  panel.appendChild(heading);

  const createCard = el("div", "character-create-card");
  createCard.appendChild(el("h3", "", "创建新的角色个体"));
  const fields = el("div", "character-create-fields");
  const roleSelect = document.createElement("select");
  for (const role of prep.roles ?? []) {
    const option = document.createElement("option");
    option.value = role.id;
    option.textContent = role.world
      ? `${role.name} · ${prepLiquidName(role.liquid ?? role.world.liquid)} / ${prepShapeName(prep, role.world.shape)}`
      : `${role.name} · 无资源域（仍可保存独立模块配置）`;
    roleSelect.appendChild(option);
  }
  const nameInput = document.createElement("input");
  nameInput.type = "text";
  nameInput.maxLength = 48;
  nameInput.placeholder = "个体名称（可留空，使用模板名称）";
  fields.appendChild(roleSelect);
  fields.appendChild(nameInput);
  const exclusiveSkillHint = el("div", "loadout-sub");
  const describeSelectedRoleExclusiveSkills = () => {
    const selectedRole = (prep.roles ?? []).find((item) => item.id === roleSelect.value);
    const exclusive = prepExclusiveSkillsForRole(prep, selectedRole).map((skill) => `${skill.name}（${skill.id}）`).join("、");
    exclusiveSkillHint.textContent = exclusive
      ? `技能定义标签（不限制安装）：${exclusive}`
      : "技能定义未标注专属角色标签。";
  };
  roleSelect.addEventListener("change", describeSelectedRoleExclusiveSkills);
  describeSelectedRoleExclusiveSkills();
  createCard.appendChild(fields);
  createCard.appendChild(exclusiveSkillHint);
  const createCharacterButton = button("创建并加入我的角色队伍", async () => {
    if (busySlot.value || !roleSelect.value) return;
    try {
      busySlot.value = true;
      const result = await writeCommand(API.createCharacter, {
        revision: prep.view.revision,
        roleId: roleSelect.value,
        name: nameInput.value.trim() || null,
      });
      prepNoticeSlot.value = result.accepted === false
        ? "创建角色个体未接受：" + writeRejectText(result.reject)
        : "新的角色个体已保存到当前玩家的持久角色库。";
    } catch (error) {
      prepNoticeSlot.value = "创建角色个体失败：" + error.message;
    } finally {
      busySlot.value = false;
      render();
    }
  }, "order");
  createCharacterButton.disabled = busySlot.value || !!state.characterCollection?.archiveWarning;
  createCard.appendChild(createCharacterButton);
  panel.appendChild(createCard);

  const collection = state.characterCollection;
  const characters = collection?.characters ?? [];
  // 占用口径：已保存组成 + 准备草稿槽 + 未保存的编辑临时态。
  const weaponReferences = weaponReferencesInUse(prep, characters);
  const armorReferences = armorReferencesInUse(prep, characters);
  if (collection?.archiveWarning) {
    panel.appendChild(el("div", "prep-notice",
      `个体库存存档已进入只读保护：${collection.archiveWarning}。为避免覆盖原始数据，当前库存编辑已暂停；请先修复存档。`));
  }
  const list = el("div", "character-collection-list");
  list.appendChild(el("h3", "", `${sideName(collection?.owner)} · 已拥有 ${characters.length} 个角色个体`));
  if (!characters.length) {
    list.appendChild(el("div", "loadout-empty", "当前玩家的角色库为空。请先创建一个角色个体。"));
  }
  for (const character of characters) {
    const card = el("article", "character-owned-card");
    const title = el("div", "character-owned-title");
    title.appendChild(el("strong", "", character.name));
    card.appendChild(title);
    card.appendChild(el("div", "loadout-sub", `角色原型：${character.roleName}`));
    const identity = el("details", "detail-disclosure");
    identity.appendChild(el("summary", "", "查看个体与原型身份"));
    identity.appendChild(el("div", "loadout-detail", `个体 ID：${character.characterInstanceId}`));
    identity.appendChild(el("div", "loadout-detail", `模板 ID：${character.roleId}`));
    card.appendChild(identity);
    const deployed = (prep.view?.draftSlots ?? []).some(slot =>
      slot.characterInstanceId === character.characterInstanceId);
    const role = (prep.roles ?? []).find((item) => item.id === character.roleId);
    if (role) card.appendChild(buildCharacterInstanceProfileEditor(prep, character, role, deployed));
    if (character.loadout) {
      const loadout = character.loadout;
      const current = loadout.currentWeaponId
        ? `当前武器 ${loadout.currentWeaponName ?? loadout.currentWeaponId}`
        : "徒手";
      const reserve = loadout.reserveWeaponId
        ? `备用武器 ${loadout.reserveWeaponName ?? loadout.reserveWeaponId}（仅拥有者可见）`
        : "无备用武器";
      card.appendChild(el("div", "role-skill-hint", `已保存组成 · ${current} · ${reserve} · 防具 ${(loadout.armorInstanceIds ?? []).length} 件 · 技能实例 ${(loadout.characterSkillInstanceIds ?? []).length} 个`));
    } else {
      card.appendChild(absentBox("空组成合法态：徒手 · 0 甲池 · 无模块 · 无技能安装；部署到本场并保存后写回该个体。"));
    }
    if (role) {
      const details = el("details", "character-profile-details");
      details.appendChild(el("summary", "", "展开个体组成：只读原型 · 装备与技能实例 · 资源模块"));
      details.appendChild(buildCharacterProfile(prep, {
        role,
        characterInstanceId: character.characterInstanceId,
        name: character.name,
        loadout: character.loadout,
      }));
      card.appendChild(details);
    }

    const currentSeat = collection?.owner;
    const targetSeat = currentSeat === "Player0" ? "Player1" : "Player0";
    const targetLocked = targetSeat === "Player0" ? prep.view?.player0Locked : prep.view?.player1Locked;
    const transfer = button(`移交至${sideName(targetSeat)}（保留个体身份）`, async () => {
      if (busySlot.value || deployed || targetLocked) return;
      try {
        busySlot.value = true;
        const result = await requestJson(API.transferCharacter, {
          revision: prep.view.revision,
          characterInstanceId: character.characterInstanceId,
        });
        setState( result.state);
        prepNoticeSlot.value = result.accepted
          ? `已将个体 ${character.characterInstanceId} 移交至${sideName(targetSeat)}；角色身份保持不变，席位库存中的武器与技能实例留在原玩家。`
          : `个体移交未接受：${result.reject ?? "未知原因"}`;
      } catch (error) {
        prepNoticeSlot.value = "个体移交失败：" + error.message;
      } finally {
        busySlot.value = false;
        render();
      }
    }, "secondary small");
    transfer.disabled = busySlot.value || deployed || !!targetLocked || !!collection?.archiveWarning;
    card.appendChild(transfer);
    card.appendChild(el("div", "loadout-sub", deployed
      ? "该个体当前仍部署在本方阵容中；先清除部署，再移交到另一席位。"
      : targetLocked
        ? "目标席位已经锁定，本局不能再接收个体移交。"
        : "移交会改变持有席位，不会创建新个体；角色模板、CharacterInstanceId、装备与技能实例保持原样。"));
    list.appendChild(card);
  }
  panel.appendChild(list);

  const weapons = collection?.weapons ?? [];
  const weaponBox = el("section", "loadout-section");
  weaponBox.appendChild(el("h3", "", `${sideName(collection?.owner)} · 武器个体库存（${weapons.length}）`));
  weaponBox.appendChild(el("div", "loadout-sub", "武器模板是创建来源；每次创建都会得到独立 WeaponInstanceId。卸下角色不会销毁武器，移交角色也不会把武器库存一起移交。"));
  const weaponCreateRow = el("div", "library-add");
  const weaponDefinitionSelect = document.createElement("select");
  weaponDefinitionSelect.appendChild(new Option("选择武器模板", ""));
  for (const definition of (prep.weapons ?? [])) {
    weaponDefinitionSelect.appendChild(new Option(`${definition.name} · ${definition.category} · ${definition.id}`, definition.id));
  }
  const createWeaponButton = button("创建武器个体", async () => {
    if (busySlot.value || !weaponDefinitionSelect.value) return;
    try {
      busySlot.value = true;
      const result = await writeCommand(API.createWeaponInstance, {
        revision: prep.view.revision,
        definitionId: weaponDefinitionSelect.value,
      });
      prepNoticeSlot.value = result.accepted === false
        ? "创建武器个体未接受：" + writeRejectText(result.reject)
        : "已从模板创建独立武器个体，实例 ID 已写入当前玩家库存。";
    } catch (error) {
      prepNoticeSlot.value = "创建武器个体失败：" + error.message;
    } finally {
      busySlot.value = false;
      render();
    }
  }, "order small");
  createWeaponButton.disabled = busySlot.value || !!collection?.archiveWarning;
  weaponCreateRow.appendChild(weaponDefinitionSelect);
  weaponCreateRow.appendChild(createWeaponButton);
  weaponBox.appendChild(weaponCreateRow);
  if (!weapons.length) weaponBox.appendChild(absentBox("武器库存为空。选择一个模板创建第一个武器个体。"));
  for (const weapon of weapons) {
    const item = el("div", "loadout-item");
    const detail = el("div", "loadout-item-main");
    detail.appendChild(el("strong", "", weapon.name));
    detail.appendChild(el("div", "loadout-sub", `${weapon.category} · 模板 ${weapon.definitionId} · 技能槽 ${weapon.skillSlotCapacity}`));
    detail.appendChild(el("div", "loadout-detail mono", `WeaponInstanceId：${weapon.instanceId}`));
    item.appendChild(detail);

    const definition = (prep.weapons ?? []).find(entry => entry.id === weapon.definitionId);
    const baseProfile = weapon.profile ?? (definition ? {
      name: definition.name,
      hitCount: definition.hitCount,
      range: definition.range,
      targetMode: definition.targetMode,
      tickModifier: definition.tickModifier,
      damagePanel: definition.damagePanel ?? [],
      attackKind: definition.attackKind,
      physicalCoefficientBasisPoints: definition.physicalCoefficientBasisPoints,
      magicCoefficientBasisPoints: definition.magicCoefficientBasisPoints,
      segmentMultipliersBasisPoints: definition.segmentMultipliersBasisPoints ?? null,
    } : null);
    if (baseProfile) {
      const profile = {
        ...baseProfile,
        damagePanel: (baseProfile.damagePanel ?? []).map(component => ({ ...component })),
        segmentMultipliersBasisPoints: baseProfile.segmentMultipliersBasisPoints
          ? [...baseProfile.segmentMultipliersBasisPoints] : null,
      };
      const editor = el("details", "character-profile-details");
      editor.appendChild(el("summary", "", "编辑武器个体属性"));
      const fields = el("div", "loadout-fields");
      const nameLabel = el("label", "prep-field wide");
      nameLabel.appendChild(el("span", "", "个体名称"));
      const nameInput = el("input");
      nameInput.type = "text";
      nameInput.value = profile.name ?? weapon.name;
      nameInput.addEventListener("input", () => { profile.name = nameInput.value; });
      nameLabel.appendChild(nameInput);
      fields.appendChild(nameLabel);
      fields.appendChild(prepNumber("攻击段数", profile.hitCount, value => { profile.hitCount = value; }, 1));
      fields.appendChild(prepNumber("射程", profile.range, value => { profile.range = value; }, 1));
      fields.appendChild(prepNumber("Tick 修正", profile.tickModifier, value => { profile.tickModifier = value; }, -999));
      fields.appendChild(prepSelect("目标模式", profile.targetMode, [
        { value: "Single", label: "单体" },
        { value: "Group", label: "群体" },
        { value: "Random", label: "随机" },
      ], value => { profile.targetMode = value; }));
      fields.appendChild(prepSelect("攻击类型", profile.attackKind, [
        { value: "Physical", label: "物理" },
        { value: "Magic", label: "魔法" },
      ], value => { profile.attackKind = value; }));
      fields.appendChild(prepNumber("物理系数（基点）", profile.physicalCoefficientBasisPoints, value => { profile.physicalCoefficientBasisPoints = value; }, 0));
      fields.appendChild(prepNumber("魔法系数（基点）", profile.magicCoefficientBasisPoints, value => { profile.magicCoefficientBasisPoints = value; }, 0));
      for (const component of profile.damagePanel) {
        fields.appendChild(prepNumber(`伤害面板 · ${prepChannelName(component.channel)}`, component.amount,
          value => { component.amount = value; }, 1));
      }
      editor.appendChild(fields);
      const saveProfile = button("保存武器个体属性", async () => {
        if (busySlot.value) return;
        try {
          busySlot.value = true;
          const result = await writeCommand(API.updateWeaponProfile, {
            revision: prep.view.revision,
            weaponInstanceId: weapon.instanceId,
            profile,
          });
          prepNoticeSlot.value = result.accepted === false
            ? "保存武器个体属性未接受：" + writeRejectText(result.reject)
            : `武器个体 ${weapon.instanceId} 的独立属性已保存；共享模板未被修改。`;
        } catch (error) {
          prepNoticeSlot.value = "保存武器个体属性失败：" + error.message;
        } finally {
          busySlot.value = false;
          render();
        }
      }, "small");
      saveProfile.disabled = busySlot.value || !!collection?.archiveWarning;
      editor.appendChild(saveProfile);
      item.appendChild(editor);
    }

    const installed = weaponReferences.has(weapon.instanceId);
    const removeWeapon = button("删除", async () => {
      if (busySlot.value || installed) return;
      try {
        busySlot.value = true;
        const result = await writeCommand(API.deleteWeaponInstance, {
          revision: prep.view.revision,
          weaponInstanceId: weapon.instanceId,
        });
        prepNoticeSlot.value = result.accepted === false
          ? "删除武器个体未接受：" + writeRejectText(result.reject)
          : "武器个体已从当前玩家库存删除。";
      } catch (error) {
        prepNoticeSlot.value = "删除武器个体失败：" + error.message;
      } finally {
        busySlot.value = false;
        render();
      }
    }, "ghost small");
    removeWeapon.disabled = busySlot.value || installed || !!collection?.archiveWarning;
    item.appendChild(removeWeapon);
    if (installed) item.appendChild(el("div", "loadout-sub", "当前仍被角色组成、准备草稿槽或尚未保存的编辑槽位引用；先卸下武器再删除。"));
    weaponBox.appendChild(item);
  }
  panel.appendChild(weaponBox);

  const armors = collection?.armors ?? [];
  const armorBox = el("section", "loadout-section");
  armorBox.appendChild(el("h3", "", `${sideName(collection?.owner)} · 防具个体库存（${armors.length}）`));
  armorBox.appendChild(el("div", "loadout-sub", "防具模板只负责创建来源；防御值与通道抗性保存在独立 ArmorInstanceProfile 中。角色组合引用具体防具个体 ID。"));
  const armorCreateRow = el("div", "library-add");
  const armorDefinitionSelect = document.createElement("select");
  armorDefinitionSelect.appendChild(new Option("选择防具模板", ""));
  for (const definition of (prep.armors ?? [])) {
    armorDefinitionSelect.appendChild(new Option(`${definition.name} · ${definition.id}`, definition.id));
  }
  const createArmorButton = button("创建防具个体", async () => {
    if (busySlot.value || !armorDefinitionSelect.value) return;
    try {
      busySlot.value = true;
      const result = await writeCommand(API.createArmorInstance, {
        revision: prep.view.revision,
        definitionId: armorDefinitionSelect.value,
      });
      prepNoticeSlot.value = result.accepted === false
        ? "创建防具个体未接受：" + writeRejectText(result.reject)
        : "已创建独立防具个体；后续编辑只修改该实例的 Profile。";
    } catch (error) {
      prepNoticeSlot.value = "创建防具个体失败：" + error.message;
    } finally {
      busySlot.value = false;
      render();
    }
  }, "order small");
  createArmorButton.disabled = busySlot.value || !!collection?.archiveWarning;
  armorCreateRow.appendChild(armorDefinitionSelect);
  armorCreateRow.appendChild(createArmorButton);
  armorBox.appendChild(armorCreateRow);
  if (!armors.length) armorBox.appendChild(absentBox("防具库存为空。选择一个模板创建第一个防具个体。"));
  for (const armor of armors) {
    const item = el("div", "loadout-item");
    const detail = el("div", "loadout-item-main");
    const profile = {
      ...(armor.profile ?? {}),
      channelResistances: (armor.profile?.channelResistances ?? []).map(entry => ({ ...entry })),
    };
    detail.appendChild(el("strong", "", profile.name ?? armor.name));
    detail.appendChild(el("div", "loadout-sub", `模板 ${armor.definitionId} · 物理甲 ${profile.physicalArmor ?? 0} · 魔法甲 ${profile.magicArmor ?? 0}`));
    detail.appendChild(el("div", "loadout-detail mono", `ArmorInstanceId：${armor.instanceId}`));
    item.appendChild(detail);

    const editor = el("details", "character-profile-details");
    editor.appendChild(el("summary", "", "编辑防具个体属性"));
    const fields = el("div", "loadout-fields");
    const nameLabel = el("label", "prep-field wide");
    nameLabel.appendChild(el("span", "", "个体名称"));
    const nameInput = el("input");
    nameInput.type = "text";
    nameInput.value = profile.name ?? armor.name;
    nameInput.addEventListener("input", () => { profile.name = nameInput.value; });
    nameLabel.appendChild(nameInput);
    fields.appendChild(nameLabel);
    fields.appendChild(prepNumber("物理防御", profile.physicalArmor ?? 0, value => { profile.physicalArmor = value; }, 0));
    fields.appendChild(prepNumber("法术防御", profile.magicArmor ?? 0, value => { profile.magicArmor = value; }, 0));
    for (const resistance of profile.channelResistances) {
      fields.appendChild(prepNumber(`${prepChannelName(resistance.channel)} 抗性（基点）`, resistance.bonusBasisPoints,
        value => { resistance.bonusBasisPoints = value; }, 1));
    }
    editor.appendChild(fields);
    const saveArmorProfile = button("保存防具个体属性", async () => {
      if (busySlot.value) return;
      try {
        busySlot.value = true;
        const result = await writeCommand(API.updateArmorProfile, {
          revision: prep.view.revision,
          armorInstanceId: armor.instanceId,
          profile,
        });
        prepNoticeSlot.value = result.accepted === false
          ? "保存防具个体属性未接受：" + writeRejectText(result.reject)
          : `防具个体 ${armor.instanceId} 的独立防御与抗性已保存；共享模板未被修改。`;
      } catch (error) {
        prepNoticeSlot.value = "保存防具个体属性失败：" + error.message;
      } finally {
        busySlot.value = false;
        render();
      }
    }, "small");
    saveArmorProfile.disabled = busySlot.value || !!collection?.archiveWarning;
    editor.appendChild(saveArmorProfile);
    item.appendChild(editor);

    const installed = armorReferences.has(armor.instanceId);
    const removeArmor = button("删除", async () => {
      if (busySlot.value || installed) return;
      try {
        busySlot.value = true;
        const result = await writeCommand(API.deleteArmorInstance, {
          revision: prep.view.revision,
          armorInstanceId: armor.instanceId,
        });
        prepNoticeSlot.value = result.accepted === false
          ? "删除防具个体未接受：" + writeRejectText(result.reject)
          : "防具个体已从当前玩家库存删除。";
      } catch (error) {
        prepNoticeSlot.value = "删除防具个体失败：" + error.message;
      } finally {
        busySlot.value = false;
        render();
      }
    }, "ghost small");
    removeArmor.disabled = busySlot.value || installed || !!collection?.archiveWarning;
    item.appendChild(removeArmor);
    if (installed) item.appendChild(el("div", "loadout-sub", "该防具个体仍被角色组成、准备草稿槽或尚未保存的编辑槽位引用；先卸下再删除。"));
    armorBox.appendChild(item);
  }
  panel.appendChild(armorBox);
  return panel;
}
  return { buildPrototypeCard, buildCharacterProfile, buildCharacterInstanceProfileEditor, buildCharacterCollectionPanel };
}
