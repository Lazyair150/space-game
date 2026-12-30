import { el, button } from "../core/dom.js";
import { absentBox, prepSelect } from "./preparation.js";

// Character identity, armor and weapon composition editors for a draft slot.
export function createPreparationCompositionEditor(dependencies) {
  const { getState, render, getPrepNotice, setPrepNotice, prepShapeName, prepChannelName, prepEditorFromSlot, prepResetLoadout, buildPrototypeCard, sideName } = dependencies;
  const prepNoticeSlot = { get value() { return getPrepNotice(); }, set value(next) { setPrepNotice(next); } };

  function buildIdentityFields(slot, seatNumber, prep, view, editor, role, activeTab) {
    const state = getState();
    const fields = el("div", "prep-tab-fields");
    fields.hidden = activeTab !== "identity";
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
    fields.appendChild(prepSelect("我的角色个体（引用收藏中的原实例）", editor.characterInstanceId, characterOptions, (value) => {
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
      fields.appendChild(buildPrototypeCard(prep, role, editor.characterInstanceId, owned?.name ?? role.name));
    }
    fields.appendChild(el("div", "prep-tab-hint", "这里只确认角色个体与其只读原型。武器、防具、技能实例与资源模块在其独立的组成面板中编辑；阵地节点在「部署与阵位」单独安排。"));
    return fields;
  }

  function buildArmorFields(editor, role, activeTab) {
    const state = getState();
    const fields = el("div", "prep-tab-fields");
    fields.hidden = activeTab !== "armor";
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
      fields.appendChild(armorBox);
    } else {
      fields.appendChild(absentBox("请先选择角色个体，再编辑其防具组成。"));
    }
    return fields;
  }

  function buildWeaponFields(prep, editor, role, activeTab) {
    const state = getState();
    const fields = el("div", "prep-tab-fields");
    fields.hidden = activeTab !== "weapons";
    const allowedWeaponCategories = new Set(role?.weaponCategories ?? []);
    const ownedWeaponInstances = state.characterCollection?.weapons ?? [];
    const compatibleWeaponInstances = role
      ? ownedWeaponInstances.filter((weapon) => allowedWeaponCategories.has(weapon.category))
      : [];
    fields.appendChild(el("div", "role-skill-hint", role
      ? (allowedWeaponCategories.size
        ? `该角色允许使用的武器类型：${Array.from(allowedWeaponCategories).join("、")}。其他类型不会作为装备候选。`
        : "该角色没有配置可使用的武器类型；当前只能保持徒手。")
      : "请先选择角色个体，再显示符合其武器类型限制的候选。"));
    if (!editor.currentWeaponId) fields.appendChild(absentBox("徒手：当前武器槽为空（不装备武器，合法）"));
    if (!editor.reserveWeaponId) fields.appendChild(absentBox("备用武器槽为空（无隐藏预备，合法）"));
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
    const selectableWeapons = prep.weapons ?? [];
    const weaponOptions = buildWeaponOptions(editor.currentWeaponInstanceId);
    const reserveOptions = buildWeaponOptions(editor.reserveWeaponInstanceId);
    const currentWeapon = selectableWeapons.find((weapon) => weapon.id === editor.currentWeaponId);
    const reserveWeapon = selectableWeapons.find((weapon) => weapon.id === editor.reserveWeaponId);
    const currentWeaponInstance = ownedWeaponInstances.find((weapon) => weapon.instanceId === editor.currentWeaponInstanceId);
    const reserveWeaponInstance = ownedWeaponInstances.find((weapon) => weapon.instanceId === editor.reserveWeaponInstanceId);
    if (currentWeapon && !allowedWeaponCategories.has(currentWeapon.category)) {
      fields.appendChild(absentBox(`当前武器类型“${currentWeapon.category}”不符合角色限制，请替换或清空。`));
    }
    if (reserveWeapon && !allowedWeaponCategories.has(reserveWeapon.category)) {
      fields.appendChild(absentBox(`备用武器类型“${reserveWeapon.category}”不符合角色限制，请替换或清空。`));
    }
    if (!compatibleWeaponInstances.length) {
      fields.appendChild(absentBox("当前库存没有兼容武器个体。请先到「我的角色个体库」的武器个体库存，从模板创建一个武器实例。"));
    }
    fields.appendChild(prepSelect("当前武器个体", editor.currentWeaponInstanceId, weaponOptions, (value) => {
      const instance = ownedWeaponInstances.find((weapon) => weapon.instanceId === value);
      editor.currentWeaponInstanceId = instance?.instanceId ?? null;
      editor.currentWeaponId = instance?.definitionId ?? null;
      editor.currentWeaponSkillInstanceIds = instance?.skillInstanceIds ?? [];
      render();
    }));
    fields.appendChild(prepSelect("备用武器个体（仅本席可见）", editor.reserveWeaponInstanceId, reserveOptions, (value) => {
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
      fields.appendChild(detail);
    };
    renderWeaponInstance(currentWeaponInstance, "当前武器个体");
    renderWeaponInstance(reserveWeaponInstance, "备用武器个体");
    return fields;
  }

  return { buildIdentityFields, buildArmorFields, buildWeaponFields };
}
