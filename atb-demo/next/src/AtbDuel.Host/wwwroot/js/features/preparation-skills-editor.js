import { describeSkillTier, patternAffectedLabel } from "../core/combat-semantics.js";
import { el, button } from "../core/dom.js";
import { prepCheck, prepSelect, prepSeatSkillInventory, prepExclusiveSkillRoles, prepExclusiveRoleNames, prepNewOrderId, prepSkillOrdersWire, prepOrderLevelSummary, prepOrderLiquid } from "./preparation.js";

// Skill instance and order-slot editor for preparation compositions.
export function createPreparationSkillsEditor(dependencies) {
  const { render, getPrepNotice, setPrepNotice, prepShapeId, prepShapeValue, configureSkillOrders, createSkillInstance, deleteSkillInstance } = dependencies;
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

  return { prepSkillEquipmentEditor };
}
