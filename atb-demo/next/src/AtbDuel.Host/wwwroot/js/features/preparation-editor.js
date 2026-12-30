import { describePatternSummary, patternAffectedLabel } from "../core/combat-semantics.js";
import { el, button } from "../core/dom.js";
import { absentBox, prepLoadoutSummary, battlefieldDefaultCell } from "./preparation.js";
import { createPreparationCompositionEditor } from "./preparation-composition-editor.js";
import { createPreparationModulesEditor } from "./preparation-modules-editor.js";
import { createPreparationSkillsEditor } from "./preparation-skills-editor.js";

// Preparation editor composition root: slot identity, saved loadout disclosure and
// sub-editor wiring for composition, modules, and skills/orders.
export function createPreparationEditor(dependencies) {
  const { getState, render, getPrepNotice, setPrepNotice, getPrepEditing, setPrepEditing, prepShapeId, prepShapeValue, prepChannelName, prepShapeName, prepLiquidName, producerOutputLabel, prepEditorFromSlot, prepResetLoadout, buildPrototypeCard, sideName, savePrepSlot, startEditingSlot, submitPreparation, configureSkillOrders, createSkillInstance, deleteSkillInstance } = dependencies;
  const prepNoticeSlot = { get value() { return getPrepNotice(); }, set value(next) { setPrepNotice(next); } };

  const skillsEditor = createPreparationSkillsEditor({
    render, getPrepNotice, setPrepNotice, prepShapeId, prepShapeValue,
    configureSkillOrders, createSkillInstance, deleteSkillInstance,
  });
  const modulesEditor = createPreparationModulesEditor({
    getState, render, getPrepNotice, setPrepNotice, prepShapeId, prepShapeValue,
    prepShapeName, prepLiquidName, producerOutputLabel,
    prepSkillEquipmentEditor: skillsEditor.prepSkillEquipmentEditor,
  });
  const compositionEditor = createPreparationCompositionEditor({
    getState, render, getPrepNotice, setPrepNotice, prepShapeName, prepChannelName,
    prepEditorFromSlot, prepResetLoadout, buildPrototypeCard, sideName,
  });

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
            `Lv.${tier.level} ≥${tier.minimumTotalJars} JAR · ${tier.effect} ${tier.value} · ${patternAffectedLabel(tier.affected) ?? tier.targetSide} · ${tier.maxTargets}目标 · 射程${tier.range} · ${describePatternSummary(tier)}`).join("；");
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
    const form = el("div", "slot-form");
    form.appendChild(compositionEditor.buildIdentityFields(slot, seatNumber, prep, view, editor, role, activeTab));
    form.appendChild(compositionEditor.buildArmorFields(editor, role, activeTab));
    form.appendChild(compositionEditor.buildWeaponFields(prep, editor, role, activeTab));
    card.appendChild(form);
    if (activeTab === "resources" || activeTab === "skills") {
      card.appendChild(modulesEditor.prepEditorManagers(slot, editor, role, activeTab));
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

  return {
    prepSkillEquipmentEditor: skillsEditor.prepSkillEquipmentEditor,
    prepEditorManagers: modulesEditor.prepEditorManagers,
    buildDraftSlot,
  };
}
