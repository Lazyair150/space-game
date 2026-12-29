import { describeSkillTier, patternAffectedLabel } from "../core/combat-semantics.js";
// Preparation editor: slot identity, weapon/armor composition, resource modules, skills and orders.
import { el, button } from "../core/dom.js";
import { producerOutputLabel } from "../core/format.js";
import { absentBox, prepCheck, prepNumber, prepSelect, prepLibraryAdd, prepShapeChecks, prepSeatSkillInventory, prepExclusiveSkillRoles, prepExclusiveRoleNames, prepEditorFromSlot, prepLoadoutSummary, battlefieldDefaultCell, prepNextKey, prepResetLoadout, prepNewOrderId, prepSkillOrdersWire, prepOrderLevelSummary, prepLiquidName, prepOrderLiquid, prepShapeName, prepChannelName } from "./preparation.js";

export function createPreparationEditor(dependencies) {
  const { getState, render, getPrepNotice, setPrepNotice, getPrepEditing, setPrepEditing, prepShapeId, prepShapeValue, buildPrototypeCard, sideName, savePrepSlot, startEditingSlot, submitPreparation, configureSkillOrders, createSkillInstance, deleteSkillInstance } = dependencies;
  const prepNoticeSlot = { get value() { return getPrepNotice(); }, set value(next) { setPrepNotice(next); } };
function prepSkillEquipmentEditor(prep, editor, role) {
  const section = el("section", "loadout-section");
  section.hidden = false;
  const inventory = prepSeatSkillInventory(prep);
  const currentWeapon = (prep.weapons ?? []).find((weapon) => weapon.id === editor.currentWeaponId);
  const reserveWeapon = (prep.weapons ?? []).find((weapon) => weapon.id === editor.reserveWeaponId);
  const groups = [
    { label: "角色技能槽", kind: "Character", capacity: role.skillSlotCapacity ?? 1, property: "characterSkillInstanceIds" },
    { label: "当前武器技能槽", kind: "Weapon", capacity: currentWeapon?.skillSlotCapacity ?? 0, property: "currentWeaponSkillInstanceIds" },
    { label: "备用武器技能槽", kind: "Weapon", capacity: reserveWeapon?.skillSlotCapacity ?? 0, property: "reserveWeaponSkillInstanceIds" },
  ];
  const head = el("div", "loadout-head");
  const installedCount = groups.reduce((sum, group) => sum + (editor[group.property] ?? []).length, 0);
  head.appendChild(el("b", "", `技能槽与订单配置 · 已安装 ${installedCount}`));
  section.appendChild(head);
  section.appendChild(el("div", "loadout-sub", `当前玩家席位拥有 ${inventory.length} 个独立技能实例。技能库存归玩家席位所有；角色与武器槽位只引用库存中的实例。一个技能实例同一时间只能安装在一个槽位，卸下后仍留在玩家库存中。每个技能实例的订单槽由你手动配置需求；交付订单时按需求总 Jar 数达到的最高等级触发 Lv.1/2/3 效果。`));
  const taggedSkills = (prep.skills ?? []).filter((skill) => Array.isArray(skill.exclusiveRoleIds) && skill.exclusiveRoleIds.length);
  section.appendChild(el("div", "loadout-sub", taggedSkills.length
    ? `技能定义带有角色专属/推荐标签（${taggedSkills.length} 项）；标签只描述内容设计，不限制你安装。`
    : "技能定义未设置专属角色标签；安装由槽位类型和容量决定。"));

  const createScrollRow = el("div", "loadout-item");
  const createScrollHead = el("div", "loadout-item-head");
  createScrollHead.appendChild(el("strong", "", "从技能定义仓库创建卷轴"));
  createScrollHead.appendChild(el("span", "loadout-sub", "选择定义即可创建一份全新的独立实例，不要求已有同名卷轴。"));
  createScrollRow.appendChild(createScrollHead);
  const createScrollSelect = document.createElement("select");
  createScrollSelect.setAttribute("aria-label", "选择技能定义");
  for (const definition of (prep.skills ?? [])) {
    const option = document.createElement("option");
    option.value = definition.id;
    option.textContent = `${definition.name}（${definition.id}）`;
    createScrollSelect.appendChild(option);
  }
  createScrollRow.appendChild(createScrollSelect);
  createScrollRow.appendChild(button("创建技能卷轴", async () => {
    if (!createScrollSelect.value) return;
    await createSkillInstance(createScrollSelect.value);
  }, "primary small"));
  section.appendChild(createScrollRow);

  for (const group of groups) {
    const card = el("div", "loadout-item");
    const ids = [...(editor[group.property] ?? [])];
    const groupHead = el("div", "loadout-item-head");
    groupHead.appendChild(el("strong", "", group.label));
    groupHead.appendChild(el("span", "mono muted", `${ids.length} / ${group.capacity}`));
    card.appendChild(groupHead);
    if (group.capacity < 1) {
      card.appendChild(el("div", "loadout-empty", "该个体没有可安装技能的槽位。"));
    } else {
      for (let slotIndex = 0; slotIndex < group.capacity; slotIndex++) {
        const currentId = ids[slotIndex] ?? "";
        const options = [{ value: "", label: "空槽" }].concat(
          inventory.filter((skill) => skill.kind === group.kind).map((skill) => {
            const otherSlot = groups.some((other) => (editor[other.property] ?? []).some((id, index) =>
              id === skill.instanceId && !(other.property === group.property && index === slotIndex)));
            const exclusiveRoleIds = group.kind === "Character" ? prepExclusiveSkillRoles(prep, skill.definitionId) : [];
            const ruleLabel = exclusiveRoleIds.length
              ? `（定义标签：${prepExclusiveRoleNames(prep, exclusiveRoleIds).join("、")}；不限制安装）`
              : "";
            return {
              value: skill.instanceId,
              disabled: false,
              label: `${skill.name}${ruleLabel} · ${skill.definitionId} · ${(skill.orders ?? []).length} 个订单${otherSlot ? "（将从原槽位移入此槽）" : ""}`,
            };
          })
        );
        card.appendChild(prepSelect(`槽位 ${slotIndex + 1}`, currentId, options, (value) => {
          if (value === "") {
            const next = [...(editor[group.property] ?? [])];
            next.splice(slotIndex, 1);
            editor[group.property] = next.filter(Boolean);
          } else {
            // 一个技能实例同一时间只能安装在一个槽位：选择已安装的实例时
            // 真正执行移入，而不是复制出第二个安装引用。
            for (const other of groups) {
              if (other.property === group.property) continue;
              editor[other.property] = (editor[other.property] ?? []).filter(id => id !== value);
            }
            const next = [...(editor[group.property] ?? [])];
            const previousIndex = next.indexOf(value);
            if (previousIndex >= 0 && previousIndex !== slotIndex) next.splice(previousIndex, 1);
            next[slotIndex] = value;
            editor[group.property] = next.filter(Boolean);
          }
          render();
        }));
      }
    }
    section.appendChild(card);
  }

  const orderHead = el("div", "loadout-head");
  orderHead.appendChild(el("b", "", "技能实例的订单槽（手动配置需求）"));
  section.appendChild(orderHead);
  section.appendChild(el("div", "loadout-sub", "订单属于技能实例本身：每份订单实例可以启用/停用，需求由你逐条配置形状、液性与数量。订单交付成功后才触发技能；总 Jar 数只决定触发等级，不消耗技能实例。同一订单内「形状 + 液性」组合不可重复，会与之冲突的选项已禁用。"));
  if (!inventory.length) {
    section.appendChild(el("div", "loadout-empty", "当前没有拥有的技能实例。"));
    return section;
  }
  for (const skill of inventory) {
    const card = el("div", "loadout-item");
    card.dataset.skillInstanceId = skill.instanceId;
    const cardHead = el("div", "loadout-item-head");
    cardHead.appendChild(el("strong", "", `${skill.name} · ${skill.kind === "Character" ? "角色技能" : "武器技能"}`));
    cardHead.appendChild(el("span", "mono muted", `${skill.definitionId} · ${skill.instanceId}`));
    cardHead.appendChild(button("再创建同定义卷轴", async () => {
      await createSkillInstance(skill.definitionId);
    }, "ghost small"));
    cardHead.appendChild(button("删除此卷轴", async () => {
      await deleteSkillInstance(skill.instanceId);
    }, "ghost small"));
    card.appendChild(cardHead);
    const exclusiveRoleIds = prepExclusiveSkillRoles(prep, skill.definitionId);
    card.appendChild(el("div", "loadout-sub", exclusiveRoleIds.length
      ? `定义标签：${prepExclusiveRoleNames(prep, exclusiveRoleIds).join("、")}（信息标签，不限制安装）。`
      : "定义未标注专属角色标签。"));
    const tiers = [...(skill.definition?.powerTiers ?? [])].sort((a, b) => a.level - b.level);
    card.appendChild(el("div", "loadout-sub skill-tier-archive", "技能等级定义：" + tiers.map((tier) =>
      `Lv.${tier.level} ≥ ${tier.minimumTotalJars} Jar · ${tier.effect === "Heal" ? "治疗" : "伤害"} ${tier.value} · 射程 ${tier.range} · ${tier.targetMode}/${tier.maxTargets} · ${patternAffectedLabel(tier.affected) ?? tier.targetSide}${tier.allowSelf ? "（可对自己）" : ""} · ${describeSkillTier(tier)}`
    ).join("；")));
    const orders = skill.orders ?? [];
    if (!orders.length) card.appendChild(el("div", "loadout-empty", "订单槽为空：尚未配置订单，技能当前不会触发。"));
    for (const order of orders) {
      const row = el("div", "loadout-item skill-order-card");
      const rowHead = el("div", "loadout-item-head");
      rowHead.appendChild(el("strong", "", `订单实例 ${order.id}`));
      rowHead.appendChild(el("span", "mono muted", `总需求 ${order.totalJars} Jar · ${prepOrderLevelSummary(order)}`));
      row.appendChild(rowHead);
      row.appendChild(prepCheck("启用此订单", order.enabled !== false, async (checked) => {
        const wire = prepSkillOrdersWire(skill);
        await configureSkillOrders(skill.instanceId, wire.map((item) => item.id === order.id ? { ...item, enabled: checked } : item));
      }));
      (order.requirements ?? []).forEach((req, reqIndex) => {
        const reqRow = el("div", "requirement-row");
        const shapeValue = prepShapeId(req.shape);
        const liquidValue = prepOrderLiquid(req.liquid);
        const otherPairs = new Set((order.requirements ?? [])
          .filter((_, index) => index !== reqIndex)
          .map((item) => `${prepShapeId(item.shape)}|${prepOrderLiquid(item.liquid)}`));
        reqRow.appendChild(prepSelect("形状", shapeValue, (prep.shapes ?? []).map((shape) => ({
          value: shape.id,
          label: shape.name,
          disabled: otherPairs.has(`${shape.id}|${liquidValue}`),
        })), async (value) => {
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].shape = prepShapeValue(value);
          await configureSkillOrders(skill.instanceId, wire);
        }));
        reqRow.appendChild(prepSelect("液性", liquidValue, [
          { value: "Yin", label: "阴液" },
          { value: "Yang", label: "阳液" },
          { value: "Empty", label: "空罐" },
        ].map((option) => ({
          ...option,
          disabled: otherPairs.has(`${shapeValue}|${option.value}`),
        })), async (value) => {
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].liquid = value;
          await configureSkillOrders(skill.instanceId, wire);
        }));
        const countLabel = el("label", "prep-field");
        countLabel.appendChild(el("span", "", "数量"));
        const countInput = document.createElement("input");
        countInput.type = "number";
        countInput.min = "1";
        countInput.step = "1";
        countInput.value = String(req.count ?? 1);
        countInput.addEventListener("change", async () => {
          const count = Number(countInput.value);
          if (!Number.isInteger(count) || count < 1) { countInput.value = String(req.count ?? 1); return; }
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].count = count;
          await configureSkillOrders(skill.instanceId, wire);
        });
        countLabel.appendChild(countInput);
        reqRow.appendChild(countLabel);
        reqRow.appendChild(button("移除需求", async () => {
          if ((order.requirements ?? []).length <= 1) { prepNoticeSlot.value = "每份订单至少保留一条资源需求。"; render(); return; }
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements.splice(reqIndex, 1);
          await configureSkillOrders(skill.instanceId, wire);
        }, "ghost small"));
        row.appendChild(reqRow);
      });
      row.appendChild(el("div", "loadout-sub", `${prepOrderLevelSummary(order)}；交付成功后才结算技能效果。`));
      row.appendChild(button("＋ 添加需求", async () => {
        const wire = prepSkillOrdersWire(skill);
        const target = wire.find((item) => item.id === order.id);
        const used = new Set(target.requirements.map((item) => prepShapeId(item.shape) + "|" + prepOrderLiquid(item.liquid)));
        let nextRequirement = null;
        for (const liquid of ["Yin", "Yang", "Empty"]) {
          const shape = (prep.shapes ?? []).find((item) => !used.has(item.id + "|" + liquid));
          if (shape) { nextRequirement = { shape, liquid }; break; }
        }
        if (!nextRequirement) { prepNoticeSlot.value = "所有形状与液性的组合都已配置，请修改现有需求。"; render(); return; }
        target.requirements.push({
          shape: prepShapeValue(nextRequirement.shape.id),
          liquid: nextRequirement.liquid,
          count: 1,
        });
        await configureSkillOrders(skill.instanceId, wire);
      }, "secondary small"));
      row.appendChild(button("删除订单", async () => {
        const wire = prepSkillOrdersWire(skill).filter((item) => item.id !== order.id);
        await configureSkillOrders(skill.instanceId, wire);
      }, "ghost small"));
      card.appendChild(row);
    }
    card.appendChild(button("＋ 添加订单实例", async () => {
      const wire = prepSkillOrdersWire(skill);
      const shape = (prep.shapes ?? [])[0];
      if (!shape) return;
      // 新订单从刻意保持最小化的草稿开始；角色资源域的
      // 液性和技能威力阈值都不会预先替玩家决定订单内容。
      wire.push({
        id: prepNewOrderId(wire),
        enabled: true,
        requirements: [{ shape: prepShapeValue(shape.id), liquid: "Yin", count: 1 }],
      });
      await configureSkillOrders(skill.instanceId, wire);
    }, "secondary small"));
    section.appendChild(card);
  }
  return section;
}

function prepEditorManagers(slot, editor, role, activeTab = "resources") {
  const state = getState();
  const prep = state.preparation;
  const wrap = el("div", "loadout-stack");
  if (!role) {
    wrap.appendChild(absentBox("请先选择角色个体；组成默认全部为空（徒手、空甲、无模块），可按需从库装配。"));
    return wrap;
  }
  const world = role.world ?? null;
  const roleShape = world?.shape ? prepShapeId(world.shape) : ((prep.shapes ?? [])[0]?.id ?? null);
  if (!world) {
    wrap.appendChild(el("div", "loadout-sub", "当前角色没有资源域。生产器和工作台配置仍可独立保存；本场运行没有资源域承载这些模块，因此不会装入本场运行时，配置会保留供后续使用。"));
  }
  const skillEquipment = prepSkillEquipmentEditor(prep, editor, role);
  skillEquipment.hidden = activeTab !== "skills";
  wrap.appendChild(skillEquipment);

  // ── 生产器 ────────────────────────────────────────────────
  const prod = el("section", "loadout-section");
  prod.hidden = activeTab !== "resources";
  const prodHead = el("div", "loadout-head");
  prodHead.appendChild(el("b", "", `生产器 · ${editor.producers.length}`));
  prodHead.appendChild(button("清空", () => { editor.producers = []; render(); }, "ghost small"));
  prod.appendChild(prodHead);
  prod.appendChild(el("div", "loadout-sub", "每个生产器实例独立保存产物液性与参数；空罐不装液。新实例从生产器库选取，可覆盖参数、暂停或删除。"));
  if (!editor.producers.length) prod.appendChild(absentBox("无生产器模块：当前角色尚未安装生产器实例。"));
  for (const item of editor.producers) {
    const row = el("div", "loadout-item");
    const rowHead = el("div", "loadout-item-head");
    rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
    rowHead.appendChild(el("span", "mono muted", item.definitionId));
    row.appendChild(rowHead);
    row.appendChild(editor.producers.length && prepCheck("启用（取消即暂停）", item.enabled !== false, (checked) => { item.enabled = checked; render(); }));
    const grid = el("div", "loadout-fields");
    grid.appendChild(prepNumber("周期 tick", item.intervalTicks, (value) => { item.intervalTicks = value; }, 1));
    grid.appendChild(prepNumber("每周期产量", item.amountPerCycle, (value) => { item.amountPerCycle = value; }, 0));
    grid.appendChild(prepNumber("缓冲容量", item.bufferCapacity, (value) => { item.bufferCapacity = value; }, 0));
    grid.appendChild(prepSelect("产物", item.outputKind, [{ value: "EmptyJar", label: "空罐" }, { value: "Liquid", label: "散装液" }, { value: "Jar", label: "预装罐" }], (value) => {
      item.outputKind = value;
      item.shape = value === "Jar" || value === "EmptyJar" ? prepShapeValue(item.shape ?? roleShape) : null;
      item.liquid = value === "EmptyJar" ? "Empty" : (item.liquid === "Empty" ? "Yin" : (item.liquid ?? "Yin"));
      render();
    }));
    if (item.outputKind === "Jar" || item.outputKind === "EmptyJar") {
      grid.appendChild(prepSelect("罐形状", prepShapeId(item.shape) || roleShape, (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), (value) => { item.shape = prepShapeValue(value); render(); }));
    }
    if (item.outputKind !== "EmptyJar") {
      grid.appendChild(prepSelect("产出液性", item.liquid ?? "Yin", [{ value: "Yin", label: "阴液" }, { value: "Yang", label: "阳液" }], (value) => { item.liquid = value; render(); }));
    }
    row.appendChild(grid);
    row.appendChild(el("div", "loadout-sub", item.outputKind === "EmptyJar" ? "空罐：产出时不带液体；只按形状与工作台／改形规则配合。" : `该生产器实例产出：${prepLiquidName(item.liquid ?? "Yin")}`));
    row.appendChild(button("删除此生产器", () => { editor.producers.splice(editor.producers.indexOf(item), 1); render(); }, "ghost small"));
    prod.appendChild(row);
  }
  const producerOptions = (prep.producers ?? []).map((item) => ({
    value: item.definitionId,
    label: `${item.definitionId} · ${producerOutputLabel(item.outputKind)}${item.shape ? " " + prepShapeName(prep, item.shape) : ""} · 周期${item.intervalTicks}/产${item.amountPerCycle}/缓冲${item.bufferCapacity}`,
    disabled: false,
  }));
  prod.appendChild(prepLibraryAdd(
    prep, "生产器库", producerOptions,
    "＋ 从生产器库添加", (definitionId) => {
      const source = (prep.producers ?? []).find((item) => item.definitionId === definitionId);
      if (!source) return;
      const item = JSON.parse(JSON.stringify(source));
      item.liquid = item.outputKind === "EmptyJar" ? "Empty" : (item.liquid ?? "Yin");
      item.enabled = true;
      item.shape = item.outputKind === "Jar" || item.outputKind === "EmptyJar" ? prepShapeValue(prepShapeId(item.shape) || roleShape) : null;
      item.key = prepNextKey("p", editor.producers);
      editor.producers.push(item);
      prepNoticeSlot.value = "";
      render();
    }, false
  ));
  wrap.appendChild(prod);

  // ── 工作台 ────────────────────────────────────────────────
  const bench = el("section", "loadout-section");
  bench.hidden = activeTab !== "resources";
  const benchHead = el("div", "loadout-head");
  benchHead.appendChild(el("b", "", `工作台 · ${editor.workbenches.length}`));
  benchHead.appendChild(button("清空", () => { editor.workbenches = []; render(); }, "ghost small"));
  bench.appendChild(benchHead);
  bench.appendChild(el("div", "loadout-sub", "每单位至多一主一副；每个实例独立设置容量、接受液性、存液液性与形状集合。与资源域不匹配时由运行阶段判断。"));
  if (!editor.workbenches.length) bench.appendChild(absentBox("无工作台模块：当前角色尚未安装工作台实例。"));
  for (const item of editor.workbenches) {
    const row = el("div", "loadout-item");
    const rowHead = el("div", "loadout-item-head");
    rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
    rowHead.appendChild(el("span", "mono muted", item.definitionId));
    row.appendChild(rowHead);
    row.appendChild(prepCheck("启用", item.enabled !== false, (checked) => { item.enabled = checked; render(); }));
    const grid = el("div", "loadout-fields");
    grid.appendChild(prepSelect("占据槽", item.slot, [{ value: "Main", label: "主工作台" }, { value: "Secondary", label: "副工作台" }], (value) => { item.slot = value; render(); }));
    grid.appendChild(prepNumber("罐容量", item.jarCapacity, (value) => { item.jarCapacity = value; }, 0));
    grid.appendChild(prepNumber("液容量", item.liquidCapacity, (value) => { item.liquidCapacity = value; }, 0));
    grid.appendChild(prepNumber("已存液量", item.storedLiquidCount, (value) => { item.storedLiquidCount = value; }, 0));
    row.appendChild(grid);
    grid.appendChild(prepSelect("存液液性", item.storedLiquidType ?? "Yin", [{ value: "Yin", label: "阴液" }, { value: "Yang", label: "阳液" }, { value: "Empty", label: "空" }], (value) => { item.storedLiquidType = value; render(); }));
    row.appendChild(el("div", "loadout-sub", "接受液性（可多选，也可不接受任何液性）"));
    for (const accepted of ["Yin", "Yang"]) {
      row.appendChild(prepCheck(accepted === "Yin" ? "接受阴液" : "接受阳液", (item.acceptedLiquids ?? []).includes(accepted), (checked) => {
        const current = new Set(item.acceptedLiquids ?? []);
        if (checked) current.add(accepted); else current.delete(accepted);
        item.acceptedLiquids = [...current];
        render();
      }));
    }
    row.appendChild(el("div", "loadout-sub", "主形状（可留空；留空时不处理任何形状）"));
    row.appendChild(prepShapeChecks(prep, item.mainShapes ?? [], (shapeId, checked) => {
      const current = (item.mainShapes ?? []).map(prepShapeId);
      if (checked) {
        item.mainShapes = current.includes(shapeId) ? current : current.concat(shapeId);
        item.extraShapes = (item.extraShapes ?? []).map(prepShapeId).filter((id) => id !== shapeId);
      } else {
        item.mainShapes = current.filter((id) => id !== shapeId);
      }
      render();
    }));
    row.appendChild(el("div", "loadout-sub", "额外形状（不能与主形状重复）"));
    row.appendChild(prepShapeChecks(prep, item.extraShapes ?? [], (shapeId, checked) => {
      const current = (item.extraShapes ?? []).map(prepShapeId);
      if (checked) {
        if ((item.mainShapes ?? []).map(prepShapeId).includes(shapeId)) {
          prepNoticeSlot.value = "额外形状不能与主形状重复，请先把该形状从主形状移除。"; render(); return;
        }
        item.extraShapes = current.concat(shapeId);
      } else {
        item.extraShapes = current.filter((id) => id !== shapeId);
      }
      render();
    }));
    row.appendChild(button("删除此工作台", () => { editor.workbenches.splice(editor.workbenches.indexOf(item), 1); render(); }, "ghost small"));
    bench.appendChild(row);
  }
  const workbenchOptions = (prep.workbenches ?? []).map((item) => ({
    value: item.definitionId,
    label: `${item.definitionId} · 主[${(item.mainShapes ?? []).map((s) => prepShapeName(prep, s)).join("/")}] `,
    disabled: false,
  }));
  if (editor.workbenches.length < 2) {
    bench.appendChild(prepLibraryAdd(
      prep, "工作台库", workbenchOptions,
      "＋ 从工作台库添加", (definitionId) => {
        const source = (prep.workbenches ?? []).find((item) => item.definitionId === definitionId);
        if (!source) return;
        if (editor.workbenches.length >= 2) { prepNoticeSlot.value = "每单位至多一主一副两个工作台。"; render(); return; }
        const item = JSON.parse(JSON.stringify(source));
        const used = editor.workbenches.map((entry) => entry.slot);
        item.slot = !used.includes("Main") ? "Main" : (item.slot === "Secondary" ? "Secondary" : (!used.includes("Secondary") ? "Secondary" : item.slot));
        item.acceptedLiquids = [...(item.acceptedLiquids ?? [])];
        item.storedLiquidType = item.storedLiquidType ?? "Yin";
        item.enabled = true;
        item.key = prepNextKey("w", editor.workbenches);
        editor.workbenches.push(item);
        prepNoticeSlot.value = "";
        render();
      }, false
    ));
  }
  if (editor.workbenches.length === 0) bench.appendChild(absentBox("空工作台组成：无罐成形／处理能力，合法态。"));
  wrap.appendChild(bench);

  return wrap;
}

function buildDraftSlot(slot, seatNumber, prep, view, activeTab = "identity") {
  const state = getState();
  const editor = getPrepEditing()[slot.slotIndex];
  const card = el("div", "roster-slot " + (seatNumber === 0 ? "p0" : "p1"));
  const title = el("div", "slot-title");
  title.appendChild(el("b", "", `槽位 ${slot.slotIndex + 1}`));
  title.appendChild(el("span", "", `单位 #${slot.cell ?? battlefieldDefaultCell(view.battlefield, seatNumber, slot.slotIndex)}`));
  card.appendChild(title);

  if (!editor && slot.roleId) {
    const saved = el("div", "slot-saved");
    saved.appendChild(el("div", ""));
    saved.lastChild.appendChild(el("strong", "", slot.roleName ?? slot.roleId));
    saved.appendChild(el("div", "", "角色个体已保存 · 等待战场布阵"));
    const identity = el("details", "detail-disclosure");
    identity.appendChild(el("summary", "", "查看身份与部署标识"));
    identity.appendChild(el("div", "loadout-detail", `模板 ID：${slot.roleId}`));
    identity.appendChild(el("div", "loadout-detail", `个体 ID：${slot.characterInstanceId ?? slot.roleInstanceId ?? "—"}`));
    identity.appendChild(el("div", "loadout-detail", `席位：${sideName(seatNumber === 0 ? "Player0" : "Player1")} · 部署槽位：${slot.slotIndex + 1}`));
    saved.appendChild(identity);
    saved.appendChild(slot.currentWeaponId
      ? el("div", "", `当前武器：${slot.currentWeaponName ?? slot.currentWeaponId}`)
      : absentBox("徒手（空武器槽）合法态"));
    saved.appendChild(slot.reserveWeaponId
      ? el("div", "private", `备用武器：${slot.reserveWeaponName ?? slot.reserveWeaponId}（仅本席可见）`)
      : absentBox("无备用武器 · 空组成合法"));
    const summary = prepLoadoutSummary(prep, slot);
    saved.appendChild(el("div", "role-skill-hint", summary.line));
    const effective = slot.effectiveAttributes;
    if (effective) {
      const effectiveDetails = el("details", "detail-disclosure");
      effectiveDetails.appendChild(el("summary", "", "查看组合有效属性与修正来源"));
      effectiveDetails.appendChild(el("div", "loadout-detail",
        `生命上限 ${effective.maxHp} · 物理攻击 ${effective.physicalAttack} · 法术攻击 ${effective.magicAttack}`));
      effectiveDetails.appendChild(el("div", "loadout-detail",
        `角色基础节拍 ${effective.baseTick} + 当前武器修正 ${effective.currentWeaponTickModifier} = 有效读条目标 ${effective.effectiveTickTarget}`));
      if (effective.currentWeapon) {
        effectiveDetails.appendChild(el("div", "loadout-detail",
          `读条修正来源：${effective.currentWeapon.name}（${effective.currentWeapon.instanceId}）`));
      }
      effectiveDetails.appendChild(el("div", "loadout-detail",
        `物理甲池 ${effective.physicalArmor} · 法术甲池 ${effective.magicArmor}`));
      for (const armor of effective.armorSources ?? []) {
        effectiveDetails.appendChild(el("div", "loadout-detail",
          `防御来源：${armor.name}（${armor.instanceId}）· 物理 ${armor.physicalArmor} · 法术 ${armor.magicArmor}`));
      }
      for (const resistance of effective.channelResistances ?? []) {
        const source = resistance.sourceArmorInstanceIds?.length
          ? ` · 来源 ${resistance.sourceArmorInstanceIds.join("、")}`
          : "";
        effectiveDetails.appendChild(el("div", "loadout-detail",
          `${resistance.channel} 抗性 ${resistance.basisPoints}${source}`));
      }
      if (effective.resourceShapeId || effective.resourceLiquid) {
        effectiveDetails.appendChild(el("div", "loadout-detail",
          `资源域：${effective.resourceShapeId ?? "未配置"} · ${effective.resourceLiquid ?? "未配置"} · 初始资源区容量 ${effective.resourceZoneInitialCapacity ?? 0}`));
        const jarStocks = effective.resourceJarStocks ?? [];
        if (jarStocks.length) {
          for (const stock of jarStocks) {
            effectiveDetails.appendChild(el("div", "loadout-detail",
              `初始 JAR：${prepShapeName(prep, stock.shapeId)} · ${stock.liquid} × ${stock.count}`));
          }
        } else {
          effectiveDetails.appendChild(el("div", "loadout-detail", "初始 JAR 库存：空"));
        }
      }
      effectiveDetails.appendChild(el("div", "loadout-detail",
        `已安装技能实例：${(effective.installedSkillInstanceIds ?? []).length}（技能效果在触发时结算，不作为常驻属性加算）`));

      const sourceDetails = el("details", "detail-disclosure");
      sourceDetails.appendChild(el("summary", "", "查看模板默认值与个体本体属性"));
      const characterTemplate = effective.characterTemplateDefaults;
      const characterIndividual = effective.characterIndividualValues;
      if (characterTemplate && characterIndividual) {
        sourceDetails.appendChild(el("div", "loadout-detail",
          `角色模板：${characterTemplate.name} · HP ${characterTemplate.maxHp} · 节拍 ${characterTemplate.baseTick} · 物攻 ${characterTemplate.physicalAttack} · 法攻 ${characterTemplate.magicAttack} · 技能槽 ${characterTemplate.skillSlotCapacity} · 武器类别 ${(characterTemplate.weaponCategories ?? []).join("、")}`));
        sourceDetails.appendChild(el("div", "loadout-detail",
          `角色个体：HP ${characterIndividual.maxHp} · 节拍 ${characterIndividual.baseTick} · 物攻 ${characterIndividual.physicalAttack} · 法攻 ${characterIndividual.magicAttack} · 技能槽 ${characterIndividual.skillSlotCapacity} · 武器类别 ${(characterIndividual.weaponCategories ?? []).join("、")}`));
        const templateWorld = characterTemplate.world;
        const individualWorld = characterIndividual.resourceWorld;
        sourceDetails.appendChild(el("div", "loadout-detail",
          `角色资源模板：${templateWorld ? prepShapeName(prep, templateWorld.shape.value ?? templateWorld.shape) + " · " + templateWorld.liquid + " · 容量 " + templateWorld.resourceZoneInitialCapacity : "无资源域"}`));
        sourceDetails.appendChild(el("div", "loadout-detail",
          `角色资源个体：${individualWorld ? prepShapeName(prep, individualWorld.shapeId) + " · " + individualWorld.liquid + " · 容量 " + individualWorld.resourceZoneInitialCapacity : "无资源域"}`));
        for (const stock of individualWorld?.jarStocks ?? []) {
          sourceDetails.appendChild(el("div", "loadout-detail",
            `角色个体库存：${prepShapeName(prep, stock.shapeId)} · ${stock.liquid} × ${stock.count}`));
        }
      }

      const formatWeaponPanel = panel => (panel ?? [])
        .map(component => component.channel + ":" + component.amount)
        .join(" / ") || "无";
      const formatSegmentMultipliers = values => (values ?? [])
        .map(value => (value / 10000).toFixed(2))
        .join(" / ") || "默认 1.00";
      for (const source of effective.weaponProfileSources ?? []) {
        const template = source.templateDefaults;
        const individual = source.individualValues;
        const effectiveWeapon = source.effectiveValues;
        sourceDetails.appendChild(el("div", "loadout-detail",
          `${source.slot}（${source.instanceId}）模板：${template.name} · 类别 ${template.category} · 技能槽 ${template.skillSlotCapacity} · ${template.hitCount} 段 · 射程 ${template.range} · Tick ${template.tickModifier} · ${template.attackKind} · 物/法系数 ${template.physicalCoefficientBasisPoints}/${template.magicCoefficientBasisPoints} · 面板 ${formatWeaponPanel(template.damagePanel)} · 段倍率 ${formatSegmentMultipliers(template.segmentMultipliersBasisPoints)}`));
        sourceDetails.appendChild(el("div", "loadout-detail",
          `${source.slot}个体：${individual.name} · 技能槽 ${individual.skillSlotCapacity} · ${individual.hitCount} 段 · 射程 ${individual.range} · Tick ${individual.tickModifier} · ${individual.attackKind} · 物/法系数 ${individual.physicalCoefficientBasisPoints}/${individual.magicCoefficientBasisPoints} · 面板 ${formatWeaponPanel(individual.damagePanel)} · 段倍率 ${formatSegmentMultipliers(individual.segmentMultipliersBasisPoints)}`));
        sourceDetails.appendChild(el("div", "loadout-detail",
          `${source.slot}最终生效：${effectiveWeapon.name} · 类别 ${effectiveWeapon.category} · ${effectiveWeapon.hitCount} 段 · 射程 ${effectiveWeapon.range} · Tick ${effectiveWeapon.tickModifier} · ${effectiveWeapon.attackKind} · 面板 ${formatWeaponPanel(effectiveWeapon.damagePanel)} · 段倍率 ${formatSegmentMultipliers(effectiveWeapon.segmentMultipliersBasisPoints)}`));
      }

      const formatArmorResistances = values => (values ?? [])
        .map(value => value.channel + ":" + value.bonusBasisPoints)
        .join(" / ") || "无";
      for (const source of effective.armorProfileSources ?? []) {
        const template = source.templateDefaults;
        const individual = source.individualValues;
        sourceDetails.appendChild(el("div", "loadout-detail",
          `防具模板（${source.instanceId}）：${template.name} · 物防 ${template.physicalArmor} · 法防 ${template.magicArmor} · 通道 ${formatArmorResistances(template.channelResistances)}`));
        sourceDetails.appendChild(el("div", "loadout-detail",
          `防具个体（${source.instanceId}）：${individual.name} · 物防 ${individual.physicalArmor} · 法防 ${individual.magicArmor} · 通道 ${formatArmorResistances(individual.channelResistances)}`));
        sourceDetails.appendChild(el("div", "loadout-detail",
          `防具最终生效（${source.instanceId}）：物防 ${source.effectiveValues.physicalArmor} · 法防 ${source.effectiveValues.magicArmor} · 通道 ${formatArmorResistances(source.effectiveValues.channelResistances)}`));
      }

      for (const source of effective.installedSkillSources ?? []) {
        const skill = source.skill;
        const tiers = (skill.definition.powerTiers ?? []).map(tier =>
          `Lv.${tier.level} ≥${tier.minimumTotalJars} JAR · ${tier.effect} ${tier.value} · ${patternAffectedLabel(tier.affected) ?? tier.targetSide} · ${tier.maxTargets}目标 · 射程${tier.range} · 形式宽度${tier.patternWidth ?? 1}${(tier.centerAnchored === true || tier.patternWidth > 1) ? " · 中心格锚定" : ""}${tier.requiresOccupant === false ? " · 可施放空格" : ""}${tier.blocker === "FirstEligible" ? " · 射线首个阻拦" : ""}`).join("；");
        const orders = (skill.orders ?? []).map(order =>
          `${order.id}：${order.totalJars} JAR · 已启用 ${order.enabled ? "是" : "否"} · 触发 Lv.${order.resolvedLevel}`).join("；") || "尚无订单";
        sourceDetails.appendChild(el("div", "loadout-detail",
          `${source.slot}：${skill.name}（${skill.instanceId} · ${skill.kind}）· ${tiers} · ${orders}`));
      }
      if ((effective.installedSkillSources ?? []).length) {
        sourceDetails.appendChild(el("div", "loadout-detail",
          "技能是订单触发效果；当前规则没有可通用叠加的常驻属性修正，因此不计入常驻攻击、防御或节拍加算。"));
      }
      saved.appendChild(effectiveDetails);
      saved.appendChild(sourceDetails);
    }
    if (summary.detail.length) {
      const loadoutIdentity = el("details", "detail-disclosure");
      loadoutIdentity.appendChild(el("summary", "", "查看模块模板身份"));
      for (const id of summary.detail) loadoutIdentity.appendChild(el("div", "loadout-detail mono", id));
      saved.appendChild(loadoutIdentity);
    }
    card.appendChild(saved);
    const controls = el("div", "slot-controls");
    controls.appendChild(button("修改此槽位", () => startEditingSlot(slot, seatNumber), "secondary small"));
    controls.appendChild(button("清空此槽位", () => submitPreparation({ operation: "ClearSlot", revision: view.revision, slotIndex: slot.slotIndex }), "ghost small"));
    card.appendChild(controls);
    return card;
  }

  if (!editor) return card;
  const role = (prep.roles ?? []).find((item) => item.id === editor.roleId) ?? null;
  const selectableWeapons = prep.weapons ?? [];
  const form = el("div", "slot-form");
  const rosterFields = el("div", "prep-tab-fields");
  rosterFields.hidden = activeTab !== "identity";
  const ownedCharacters = state.characterCollection?.characters ?? [];
  const assignedElsewhere = new Set((state.preparation?.view?.draftSlots ?? [])
    .filter((item) => item.slotIndex !== slot.slotIndex && item.characterInstanceId)
    .map((item) => item.characterInstanceId));
  const characterOptions = [{ value: "", label: "选择我的角色个体" }].concat(
    ownedCharacters.map((item) => ({
      value: item.characterInstanceId,
      label: `${item.name} · ${item.roleName} · ${item.characterInstanceId.slice(-8)}`,
      disabled: assignedElsewhere.has(item.characterInstanceId) && item.characterInstanceId !== editor.characterInstanceId,
    }))
  );
  rosterFields.appendChild(prepSelect("我的角色个体（引用收藏中的原实例）", editor.characterInstanceId, characterOptions, (value) => {
    const character = ownedCharacters.find((item) => item.characterInstanceId === value);
    if (!character) {
      editor.characterInstanceId = "";
      editor.roleId = "";
      prepNoticeSlot.value = "";
      render();
      return;
    }

    const nextRole = (prep.roles ?? []).find((item) => item.id === character.roleId);
    if (!nextRole) {
      prepNoticeSlot.value = "收藏中的角色模板已不存在，不能加入本场队伍。";
      render();
      return;
    }

    editor.characterInstanceId = character.characterInstanceId;
    editor.roleId = character.roleId;
    if (character.loadout) {
      const savedEditor = prepEditorFromSlot({
        ...character.loadout,
        characterInstanceId: character.characterInstanceId,
        roleId: character.roleId,
        slotIndex: slot.slotIndex,
        cell: slot.cell,
      }, nextRole, seatNumber, prep, view.battlefield);
      Object.assign(editor, savedEditor);
    } else {
      prepResetLoadout(editor);
    }
    prepNoticeSlot.value = "";
    render();
  }, true));
  if (role) {
    const owned = (state.characterCollection?.characters ?? []).find((item) => item.characterInstanceId === editor.characterInstanceId);
    rosterFields.appendChild(buildPrototypeCard(prep, role, editor.characterInstanceId, owned?.name ?? role.name));
  }
  rosterFields.appendChild(el("div", "prep-tab-hint", "这里只确认角色个体与其只读原型。武器、防具、技能实例与资源模块在其独立的组成面板中编辑；阵地节点在「部署与阵位」单独安排。"));
  form.appendChild(rosterFields);

  const armorFields = el("div", "prep-tab-fields");
  armorFields.hidden = activeTab !== "armor";
  if (role) {
    const armorBox = el("div", "loadout-section");
    armorBox.appendChild(el("strong", "", "防具组成（空组成＝0 甲池 / 7 通道 10000 基线，合法）"));
    const ownedArmors = state.characterCollection?.armors ?? [];
    const selectedArmors = new Set(editor.armorInstanceIds ?? []);
    if (!selectedArmors.size) armorBox.appendChild(absentBox("空甲：未装备防具个体 · 0 甲池 / 全通道基线"));
    for (const armor of ownedArmors) {
      const profile = armor.profile ?? {};
      const label = el("label", "loadout-sub");
      const checkbox = document.createElement("input");
      checkbox.type = "checkbox";
      checkbox.checked = selectedArmors.has(armor.instanceId);
      checkbox.addEventListener("change", () => {
        const next = new Set(editor.armorInstanceIds ?? []);
        if (checkbox.checked) next.add(armor.instanceId); else next.delete(armor.instanceId);
        editor.armorInstanceIds = Array.from(next);
        render();
      });
      const res = (profile.channelResistances ?? []).map((entry) => `${prepChannelName(entry.channel)} +${(entry.bonusBasisPoints / 100).toFixed(0)}%`).join("、") || "无";
      label.appendChild(checkbox);
      label.appendChild(document.createTextNode(` ${profile.name ?? armor.name}（${armor.instanceId}） · 模板 ${armor.definitionId} · 物理甲 ${profile.physicalArmor ?? 0} · 魔法甲 ${profile.magicArmor ?? 0} · 抗性 ${res}`));
      armorBox.appendChild(label);
    }
    if (!ownedArmors.length) armorBox.appendChild(absentBox("防具个体库存为空。请先在「我的角色个体库」创建防具个体。"))
    armorFields.appendChild(armorBox);
  } else {
    armorFields.appendChild(absentBox("请先选择角色个体，再编辑其防具组成。"));
  }
  form.appendChild(armorFields);

  const weaponFields = el("div", "prep-tab-fields");
  weaponFields.hidden = activeTab !== "weapons";
  const allowedWeaponCategories = new Set(role?.weaponCategories ?? []);
  const ownedWeaponInstances = state.characterCollection?.weapons ?? [];
  const compatibleWeaponInstances = role
    ? ownedWeaponInstances.filter((weapon) => allowedWeaponCategories.has(weapon.category))
    : [];
  weaponFields.appendChild(el("div", "role-skill-hint", role
    ? (allowedWeaponCategories.size
      ? `该角色允许使用的武器类型：${Array.from(allowedWeaponCategories).join("、")}。其他类型不会作为装备候选。`
      : "该角色没有配置可使用的武器类型；当前只能保持徒手。")
    : "请先选择角色个体，再显示符合其武器类型限制的候选。"));
  if (!editor.currentWeaponId) weaponFields.appendChild(absentBox("徒手：当前武器槽为空（不装备武器，合法）"));
  if (!editor.reserveWeaponId) weaponFields.appendChild(absentBox("备用武器槽为空（无隐藏预备，合法）"));
  const buildWeaponOptions = (selectedInstanceId) => {
    const options = [{ value: "", label: "空武器槽" }].concat(
      compatibleWeaponInstances.map((weapon) => ({
        value: weapon.instanceId,
        label: `${weapon.name}（${weapon.category} · ${weapon.instanceId.slice(-8)}）`,
      }))
    );
    if (selectedInstanceId && !options.some((option) => option.value === selectedInstanceId)) {
      const existing = ownedWeaponInstances.find((weapon) => weapon.instanceId === selectedInstanceId);
      if (existing) options.push({
        value: existing.instanceId,
        label: `${existing.name}（${existing.category} · 当前不兼容）`,
        disabled: true,
      });
    }
    return options;
  };
  const weaponOptions = buildWeaponOptions(editor.currentWeaponInstanceId);
  const reserveOptions = buildWeaponOptions(editor.reserveWeaponInstanceId);
  const currentWeapon = selectableWeapons.find((weapon) => weapon.id === editor.currentWeaponId);
  const reserveWeapon = selectableWeapons.find((weapon) => weapon.id === editor.reserveWeaponId);
  const currentWeaponInstance = ownedWeaponInstances.find((weapon) => weapon.instanceId === editor.currentWeaponInstanceId);
  const reserveWeaponInstance = ownedWeaponInstances.find((weapon) => weapon.instanceId === editor.reserveWeaponInstanceId);
  if (currentWeapon && !allowedWeaponCategories.has(currentWeapon.category)) {
    weaponFields.appendChild(absentBox(`当前武器类型“${currentWeapon.category}”不符合角色限制，请替换或清空。`));
  }
  if (reserveWeapon && !allowedWeaponCategories.has(reserveWeapon.category)) {
    weaponFields.appendChild(absentBox(`备用武器类型“${reserveWeapon.category}”不符合角色限制，请替换或清空。`));
  }
  if (!compatibleWeaponInstances.length) {
    weaponFields.appendChild(absentBox("当前库存没有兼容武器个体。请先到「我的角色个体库」的武器个体库存，从模板创建一个武器实例。"));
  }
  weaponFields.appendChild(prepSelect("当前武器个体", editor.currentWeaponInstanceId, weaponOptions, (value) => {
    const instance = ownedWeaponInstances.find((weapon) => weapon.instanceId === value);
    editor.currentWeaponInstanceId = instance?.instanceId ?? null;
    editor.currentWeaponId = instance?.definitionId ?? null;
    editor.currentWeaponSkillInstanceIds = instance?.skillInstanceIds ?? [];
    render();
  }));
  weaponFields.appendChild(prepSelect("备用武器个体（仅本席可见）", editor.reserveWeaponInstanceId, reserveOptions, (value) => {
    const instance = ownedWeaponInstances.find((weapon) => weapon.instanceId === value);
    editor.reserveWeaponInstanceId = instance?.instanceId ?? null;
    editor.reserveWeaponId = instance?.definitionId ?? null;
    editor.reserveWeaponSkillInstanceIds = instance?.skillInstanceIds ?? [];
    render();
  }));
  const renderWeaponInstance = (weapon, titleText) => {
    if (!weapon) return;
    const definition = selectableWeapons.find((item) => item.id === weapon.definitionId);
    const detail = el("div", "loadout-item");
    detail.appendChild(el("strong", "", `${titleText} · ${weapon.name}`));
    detail.appendChild(el("div", "loadout-sub", `武器实例：${weapon.instanceId} · 类型：${weapon.category} · 技能容量：${weapon.skillSlotCapacity ?? 1} · 已安装技能：${(weapon.skillInstanceIds ?? []).length}`));
    if (definition) {
      const panelText = (definition.damagePanel ?? []).map((c) => `${prepChannelName(c.channel)} ${c.amount}`).join(" + ");
      detail.appendChild(el("div", "loadout-sub", `武器原型属性：${definition.attackKind === "Magic" ? "魔法" : "物理"} · 面板 ${panelText} · 段数 ${definition.hitCount} · 射程 ${definition.range} · 目标模式 ${definition.targetMode}`));
    }
    weaponFields.appendChild(detail);
  };
  renderWeaponInstance(currentWeaponInstance, "当前武器个体");
  renderWeaponInstance(reserveWeaponInstance, "备用武器个体");
  form.appendChild(weaponFields);
  card.appendChild(form);
  if (activeTab === "resources" || activeTab === "skills") {
    card.appendChild(prepEditorManagers(slot, editor, role, activeTab));
  }
  const controls = el("div", "slot-controls");
  controls.appendChild(button("保存此槽位", () => savePrepSlot(slot, editor, view), "small"));
  if (role) {
    controls.appendChild(button("清空全部组成", () => {
      prepResetLoadout(editor);
      prepNoticeSlot.value = "";
      render();
    }, "secondary small"));
  }
  if (slot.roleId) {
    controls.appendChild(button("取消修改", () => { const nextEditing = { ...getPrepEditing() }; delete nextEditing[slot.slotIndex]; setPrepEditing(nextEditing); prepNoticeSlot.value = ""; render(); }, "secondary small"));
  }
  card.appendChild(controls);
  return card;
}
  return { prepSkillEquipmentEditor, prepEditorManagers, buildDraftSlot };
}
