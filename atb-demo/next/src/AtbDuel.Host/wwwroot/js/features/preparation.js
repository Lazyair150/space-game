import { describeSkillTier, describeWeaponSemantics, patternAffectedLabel } from "../core/combat-semantics.js";
import { el, button } from "../core/dom.js";
export function prepShapeId(value) {
  if (value == null) return "";
  return typeof value === "string" ? value : value.value ?? "";
}

export function prepShapeValue(value) {
  const id = prepShapeId(value);
  return id ? { value: id } : null;
}

export function prepShapeName(prep, value) {
  const id = prepShapeId(value);
  return (prep.shapes ?? []).find((shape) => shape.id === id)?.name ?? id;
}

// 服务端不同投影对液性使用枚举名或整数（0/1/2）；前端统一规范成枚举名，
// 避免同一订单内「形状 + 液性」去重与写回时因表示不一致而误判。
export function prepOrderLiquid(value) {
  if (value === "Yin" || value === 1) return "Yin";
  if (value === "Yang" || value === 2) return "Yang";
  if (value === "Empty" || value === 0) return "Empty";
  return value == null ? "" : String(value);
}

export function prepLiquidName(value) {
  const liquid = prepOrderLiquid(value);
  return liquid === "Yin" ? "阴液" : liquid === "Yang" ? "阳液" : liquid === "Empty" ? "无液" : String(value ?? "");
}

export function prepNextKey(prefix, list) {
  // 模块键是角色装配内部的实例身份，不要根据当前列表长度或最大序号
  // 推导模块键：删除最后一个模块后，旧序号可能被重新使用，
  // 使过期引用错误地指向新创建的模块。
  const existing = new Set(list.map(item => item.key).filter(Boolean));
  let candidate;
  do {
    candidate = `${prefix}-${crypto.randomUUID()}`;
  } while (existing.has(candidate));
  return candidate;
}

export function prepResetLoadout(editor) {
  // 缺席是正式合法状态：清空装配时，绝不从角色模板中
  // 静默补入默认武器、防具、模块或技能。
  editor.producers = [];
  editor.workbenches = [];
  editor.characterSkillInstanceIds = [];
  editor.currentWeaponSkillInstanceIds = [];
  editor.reserveWeaponSkillInstanceIds = [];
  editor.currentWeaponId = "";
  editor.reserveWeaponId = "";
  editor.currentWeaponInstanceId = "";
  editor.reserveWeaponInstanceId = "";
  editor.armorInstanceIds = [];
}

export function prepUnwrapSelections(items, prefix) {
  return (items ?? []).map((item, index) => {
    const definition = JSON.parse(JSON.stringify(item.definition ?? item));
    return { ...definition, key: item.key ?? prefix + (index + 1), enabled: item.enabled !== false };
  });
}

export function prepNewOrderId(existingOrders) {
  const existing = new Set((existingOrders ?? []).map(order => order.id).filter(Boolean));
  let candidate;
  do {
    candidate = `order-${crypto.randomUUID()}`;
  } while (existing.has(candidate));
  return candidate;
}

export function prepSkillOrdersWire(skill) {
  return (skill.orders ?? []).map((order) => ({
    id: order.id,
    enabled: order.enabled !== false,
    requirements: (order.requirements ?? []).map((req) => ({
      shape: prepShapeValue(prepShapeId(req.shape)),
      liquid: prepOrderLiquid(req.liquid),
      count: Number(req.count),
    })),
  }));
}

export function prepOrderLevelSummary(order) {
  if (!order.resolvedLevel) return "未达 Lv.1 门槛：交付后不触发技能";
  const effect = order.resolvedTier;
  if (!effect) return `触发 Lv.${order.resolvedLevel}`;
  return `触发 Lv.${order.resolvedLevel} · ${effect.effect === "Heal" ? "治疗" : "伤害"} ${effect.value} · 射程 ${effect.range} · ${effect.targetMode}/${effect.maxTargets}`;
}

export function prepCategoryText(prep, id) {
  const category = (prep.weaponCategories ?? []).find((item) => item.id === id);
  return category ? `${category.name}（${category.id}）` : String(id ?? "—");
}

export function prepRequirementText(prep, requirement) {
  const liquid = prepOrderLiquid(requirement.liquid);
  const shape = prepShapeId(requirement.shape);
  return `${prepShapeName(prep, shape)}×${requirement.count}（${prepLiquidName(liquid)}）`;
}

export function prepChannelName(channel) {
  const map = {
    Strike: "打击", Slash: "斩击", Wood: "木", Fire: "火", Earth: "土", Metal: "金", Water: "水",
  };
  return map[channel] ?? channel;
}

export function prepSkillLevelsText(definition) {
  const tiers = [...(definition?.powerTiers ?? [])].sort((a, b) => a.level - b.level);
  if (!tiers.length) return "未定义技能等级效果";
  return tiers.map((tier) => {
    const effect = tier.effect === "Heal" ? "治疗" : "伤害";
    const side = patternAffectedLabel(tier.affected) ?? (tier.targetSide === "Ally" ? "己方" : "敌方");
    const effects = (tier.effects ?? []).map((item) => `${item.channel ? prepChannelName(item.channel) : (item.amount < 0 ? "治疗" : "真实伤害")} ${item.amount > 0 ? "+" : ""}${item.amount}`).join(" + ");
    return `Lv.${tier.level}（需求合计 ≥ ${tier.minimumTotalJars} Jar）：${effect} ${tier.value}${effects ? ` [${effects}]` : ""} · 射程 ${tier.range} · 目标 ${tier.targetMode}/${tier.maxTargets} · ${side}${tier.allowSelf ? " · 可对自己" : ""} · ${describeSkillTier(tier)}`;
  }).join("；");
}

// Preparation workbench feature. UI state and application commands are injected;
// this module owns preparation-specific view composition and catalog interactions.
export function prepSeatSkillInventory(prep) {
  // 库存归当前玩家席位所有；装配宿主不负责划分库存所有权。
  return prep.view?.skillInventory?.instances ?? [];
}

export function prepLoadoutSummary(prep, slot) {
  const producers = slot.producers ?? [];
  const benches = slot.workbenches ?? [];
  const skillCount = (slot.characterSkillInstanceIds ?? []).length
    + (slot.currentWeaponSkillInstanceIds ?? []).length
    + (slot.reserveWeaponSkillInstanceIds ?? []).length;
  const parts = [`生产器 ${producers.length}`, `工作台 ${benches.length}`, `技能实例 ${skillCount}`];
  const line = `整备：${parts.join(" · ")}`;
  const detail = producers.map((item) => item.definition?.definitionId).concat(benches.map((item) => item.definition?.definitionId)).filter(Boolean);
  return { line, detail };
}

export function prepWeaponDefinition(prep, id) {
  return (prep.weapons ?? []).find((weapon) => weapon.id === id) ?? null;
}

export function prepExclusiveSkillRoles(prep, definitionId) {
  const skill = (prep.skills ?? []).find((item) => item.id === definitionId);
  return Array.isArray(skill?.exclusiveRoleIds) ? skill.exclusiveRoleIds : [];
}

export function prepExclusiveRoleNames(prep, roleIds) {
  return (roleIds ?? []).map((id) => {
    const role = (prep.roles ?? []).find((item) => item.id === id);
    return role ? `${role.name}（${id}）` : id;
  });
}

export function prepExclusiveSkillsForRole(prep, role) {
  return (prep.skills ?? []).filter((skill) =>
    Array.isArray(skill.exclusiveRoleIds) && skill.exclusiveRoleIds.includes(role?.id));
}

export function absentBox(label) {
  return el("div", "absent-state", label);
}

export function battlefieldSeatPositions(battlefield, seatNumber) {
  const side = seatNumber === 0 ? "Player0" : "Player1";
  return [...(battlefield?.positions ?? [])]
    .filter((position) => position.side === side)
    .sort((a, b) => a.slot - b.slot);
}

export function battlefieldDefaultCell(battlefield, seatNumber, slotIndex) {
  const positions = battlefieldSeatPositions(battlefield, seatNumber);
  return positions[slotIndex]?.cell ?? positions[0]?.cell ?? 0;
}

export function prepEditorFromSlot(slot, role, seatNumber, prep, battlefield) {
  return {
    characterInstanceId: slot.characterInstanceId ?? slot.CharacterInstanceId ?? "",
    roleId: slot.roleId ?? "",
    cell: slot.cell ?? battlefieldDefaultCell(battlefield, seatNumber, slot.slotIndex),
    currentWeaponId: slot.currentWeaponId ?? "",
    reserveWeaponId: slot.reserveWeaponId ?? "",
    currentWeaponInstanceId: slot.currentWeaponInstanceId ?? slot.CurrentWeaponInstanceId ?? "",
    reserveWeaponInstanceId: slot.reserveWeaponInstanceId ?? slot.ReserveWeaponInstanceId ?? "",
    producers: prepUnwrapSelections(slot.producers, "p"),
    workbenches: prepUnwrapSelections(slot.workbenches, "w"),
    characterSkillInstanceIds: [...(slot.characterSkillInstanceIds ?? slot.CharacterSkillInstanceIds ?? [])],
    currentWeaponSkillInstanceIds: [...(slot.currentWeaponSkillInstanceIds ?? slot.CurrentWeaponSkillInstanceIds ?? [])],
    reserveWeaponSkillInstanceIds: [...(slot.reserveWeaponSkillInstanceIds ?? slot.ReserveWeaponSkillInstanceIds ?? [])],
    armorInstanceIds: [...(slot.armorInstanceIds ?? slot.ArmorInstanceIds ?? [])],
  };
}

export function prepSelect(labelText, value, options, onChange, wide, className) {
  const label = el("label", (wide ? "wide " : "") + (className ?? ""));
  label.appendChild(el("span", "", labelText));
  const select = el("select");
  for (const option of options) {
    const node = el("option", "", option.label);
    node.value = option.value == null ? "" : String(option.value);
    if (node.value === String(value ?? "")) node.selected = true;
    if (option.disabled) node.disabled = true;
    select.appendChild(node);
  }
  select.addEventListener("change", () => onChange(select.value));
  label.appendChild(select);
  return label;
}

export function prepNumber(labelText, value, onChange, minimum) {
  const label = el("label", "prep-field");
  label.appendChild(el("span", "", labelText));
  const input = el("input");
  input.type = "number";
  input.step = "1";
  input.min = String(minimum ?? 0);
  input.value = String(value ?? 0);
  input.addEventListener("input", () => {
    if (input.value === "") return;
    const number = Number(input.value);
    if (Number.isInteger(number) && number >= (minimum ?? 0)) onChange(number);
  });
  label.appendChild(input);
  return label;
}

export function prepCheck(labelText, checked, onChange, title) {
  const label = el("label", "prep-check");
  if (title) label.title = title;
  const input = el("input");
  input.type = "checkbox";
  input.checked = !!checked;
  input.addEventListener("change", () => onChange(input.checked));
  label.appendChild(input);
  label.appendChild(el("span", "", labelText));
  return label;
}

export function prepShapeChecks(prep, selectedValues, onChange) {
  const wrap = el("div", "shape-checks");
  const selected = selectedValues.map(prepShapeId);
  for (const shape of prep.shapes ?? []) {
    wrap.appendChild(
      prepCheck(shape.name, selected.includes(shape.id), (checked) => onChange(shape.id, checked))
    );
  }
  return wrap;
}

export function prepLibraryAdd(prep, labelText, options, buttonText, onAdd, disabled) {
  const wrap = el("div", "library-add");
  const select = el("select");
  for (const option of options) {
    const node = el("option", "", option.label);
    node.value = option.value;
    if (option.disabled) node.disabled = true;
    select.appendChild(node);
  }
  const add = button(buttonText, () => {
    if (!select.value) return;
    onAdd(select.value);
  });
  add.disabled = !!disabled;
  wrap.appendChild(select);
  wrap.appendChild(add);
  return wrap;
}

export function prepProducerWire(item) {
  return {
    definitionId: item.definitionId,
    intervalTicks: item.intervalTicks,
    outputKind: item.outputKind,
    amountPerCycle: item.amountPerCycle,
    bufferCapacity: item.bufferCapacity,
    shape: item.outputKind === "Jar" || item.outputKind === "EmptyJar" ? prepShapeValue(item.shape) : null,
    liquid: item.liquid,
  };
}

export function prepWorkbenchWire(item) {
  return {
    definitionId: item.definitionId,
    slot: item.slot,
    jarCapacity: item.jarCapacity,
    liquidCapacity: item.liquidCapacity,
    mainShapes: (item.mainShapes ?? []).map(prepShapeValue).filter(Boolean),
    extraShapes: (item.extraShapes ?? []).map(prepShapeValue).filter(Boolean),
    acceptedLiquids: [...(item.acceptedLiquids ?? [])],
    storedLiquidType: item.storedLiquidType,
    storedLiquidCount: item.storedLiquidCount,
  };
}


export function createPreparationFeature(dependencies) {
  const { $, el, button, getState, isBusy, showPrepSurface, seatDisplayName, getPrepNotice, setPrepNotice, getPrepEditing, getPrepActiveTab, setPrepActiveTab, getPrepCompositionSubTab, setPrepCompositionSubTab, render, submitPreparation, buildCharacterCollectionPanel, buildDraftSlot, conceptOptions, conceptDescriptor, submitConceptSelection, conceptSlots, prepChannelName, prepSkillLevelsText, prepShapeName, prepLiquidName, producerOutputLabel, getPrototypeCatalogFilters, getHandoff, getLastSeed, resumeForPreparationSeat, getFormationEditing } = dependencies;
  function ensurePrepEditing(slots, seatNumber, prep, battlefield) {
    const prepEditing = getPrepEditing();
    for (const slot of slots) {
      if (slot.roleId || Object.prototype.hasOwnProperty.call(prepEditing, slot.slotIndex)) continue;
      prepEditing[slot.slotIndex] = prepEditorFromSlot(slot, null, seatNumber, prep, battlefield);
    }
  }

  function startEditingSlot(slot, seatNumber) {
    const state = getState();
    const prepEditing = getPrepEditing();
    const view = state.preparation.view;
    const prep = state.preparation;
    const character = (state.characterCollection?.characters ?? [])
      .find((item) => item.characterInstanceId === slot.characterInstanceId);
    const source = character?.loadout
      ? { ...character.loadout, characterInstanceId: character.characterInstanceId, roleId: character.roleId, slotIndex: slot.slotIndex, cell: slot.cell }
      : slot;
    const role = (prep.roles ?? []).find((item) => item.id === (source.roleId ?? slot.roleId)) ?? null;
    prepEditing[slot.slotIndex] = prepEditorFromSlot(source, role, seatNumber, prep, view.battlefield);
    render();
  }

  const CONCEPT_SLOTS = conceptSlots;

function renderHandoff() {
  const root = $("prepRoot");
  root.replaceChildren();
  showPrepSurface(getHandoff()?.seed ?? getLastSeed());
  if (getPrepNotice()) root.appendChild(el("div", "prep-notice", getPrepNotice()));
  const wrap = el("div", "handoff");
  const card = el("div", "handoff-card");
  if (!getHandoff()) {
    card.appendChild(el("h2", "", "等待开始一局双人热座"));
    card.appendChild(el("p", "", "新对局创建后，由当前准备协议指定首个编成席位；双方按协议顺序完成编成与交接。"));
    wrap.appendChild(card);
    root.appendChild(wrap);
    return;
  }

  const targetName = seatDisplayName(getHandoff().seat);
  const fromName = getHandoff().fromSeat ? seatDisplayName(getHandoff().fromSeat) : "上一席";
  const confirming = getHandoff().purpose === "confirm";
  card.appendChild(el(
    "span",
    "seat-badge",
    confirming ? "双方阵容已公开 · 最终确认交接" : `${fromName}已锁定 · 私有编成交接`
  ));
  card.appendChild(el("h2", "", `请把设备交给${targetName}`));
  card.appendChild(el(
    "p",
    "",
    confirming
      ? "双方阵容已经公开。请由准备协议指定的首席席位检查公开阵容并确认开始战斗。"
      : `${fromName}的角色、武器、整备与备用信息仍保存在权威会话的私有分支中；${targetName}接手前不会看到对方的私有编成。`
  ));
  if (!confirming) {
    card.appendChild(el(
      "p",
      "",
      `${targetName}接下来按准备协议完成自己的角色个体、阵位与组成编排；双方锁定后再进入公开确认。`
    ));
  }
  card.appendChild(button(
    confirming ? `我是${targetName}，确认公开阵容` : `我是${targetName}，开始编成`,
    resumeForPreparationSeat
  ));
  wrap.appendChild(card);
  root.appendChild(wrap);
}

function buildFormationSlot(slot, seatNumber, prep, view) {
  const formationEditing = getFormationEditing();
  const busy = isBusy();
  const card = el("div", "roster-slot formation-slot " + (seatNumber === 0 ? "p0" : "p1"));
  card.appendChild(el("div", "slot-title", ""));
  const title = card.lastChild;
  title.appendChild(el("b", "", `参战角色 ${slot.slotIndex + 1}`));
  title.appendChild(el("span", "", `单位 #${slot.cell ?? battlefieldDefaultCell(view.battlefield, seatNumber, slot.slotIndex)}`));
  if (!slot.roleId) {
    card.appendChild(el("div", "slot-saved", "该参战槽还没有角色个体。请先到「我的角色队伍」建立并保存角色，再回来安排站位。"));
    return card;
  }
  const role = (prep.roles ?? []).find((item) => item.id === slot.roleId) ?? null;
  const selectedCell = formationEditing[slot.slotIndex] ?? (slot.cell == null ? "" : Number(slot.cell));
  const otherByCell = new Map((view.draftSlots ?? [])
    .filter(other => other.slotIndex !== slot.slotIndex && other.roleId && other.cell != null)
    .map(other => [Number(other.cell), other]));
  const options = [{ value: "", label: slot.cell == null ? "选择一个空战场位置" : "选择战场位置" }];
  for (const position of battlefieldSeatPositions(view.battlefield, seatNumber)) {
    const cell = position.cell;
    const other = otherByCell.get(cell);
    options.push({
      value: cell,
      label: cell === Number(slot.cell)
        ? `位置 ${cell} · 当前站位`
        : other
          ? `位置 ${cell} · 与${other.roleName ?? other.roleId}交换`
          : `位置 ${cell} · 空位`,
      disabled: slot.cell == null && !!other,
    });
  }
  card.appendChild(el("div", "slot-saved", `${slot.roleName ?? slot.roleId} · 角色个体 ${slot.roleInstanceId ?? "—"}`));
  card.appendChild(prepSelect("安排到战场位置", selectedCell, options, value => {
    formationEditing[slot.slotIndex] = Number(value);
    render();
  }, true));
  card.appendChild(el("div", "prep-tab-hint formation-position-value", `当前权威站位：${slot.cell ?? "未分配"} · 待保存位置：${selectedCell}。`));
  const controls = el("div", "slot-controls");
  const save = button("保存此角色的战场位置", () => submitPreparation({
    operation: "SetPosition",
    revision: view.revision,
    slotIndex: slot.slotIndex,
    cell: selectedCell,
  }), "small");
  save.disabled = busy || selectedCell === "" || Number(selectedCell) === Number(slot.cell);
  controls.appendChild(save);
  card.appendChild(controls);
  return card;
}

function buildFormationMap(view, seatNumber) {
  const box = el("section", "loadout-section");
  box.appendChild(el("strong", "", `阵地节点拓扑（${seatDisplayName(seatNumber === 0 ? "Player0" : "Player1")}）`));
  box.appendChild(el("div", "loadout-sub", "阵地节点独立于角色个体；节点自带阵营、序号、格位与邻接关系。部署＝把个体分配到节点，不是修改个体属性。"));
  const occupantByCell = new Map((view.draftSlots ?? [])
    .filter((slot) => slot.roleId && slot.cell != null)
    .map((slot) => [Number(slot.cell), slot]));
  const map = el("div", "formation-map");
  for (const position of [...(view.battlefield?.positions ?? [])].sort((a, b) => a.slot - b.slot)) {
    const occupant = occupantByCell.get(position.cell);
    const node = el("div", "formation-node"
      + (position.side === "Player0" ? " p0" : " p1")
      + (occupant ? " occupied" : ""));
    node.appendChild(el("div", "", `${position.id} · ${position.side === "Player0" ? "玩家一" : "玩家二"} · 槽 ${position.slot} · 格 ${position.cell}`));
    node.appendChild(el("div", "loadout-sub", occupant
      ? `占用：${occupant.roleName ?? occupant.roleId}（角色个体 ${occupant.characterInstanceId ?? occupant.roleInstanceId ?? "—"}）`
      : "空节点（可部署）"));
    node.appendChild(el("div", "concept-signature", `邻接 ${(position.adjacentPositionIds ?? []).join("、") || "无"}`));
    map.appendChild(node);
  }
  box.appendChild(map);
  return box;
}

function renderConceptPanel(view, preparing) {
  const box = el("section", "concept-panel");
  box.appendChild(el("h3", "", "环境与规则概念"));
  box.appendChild(el(
    "p", "helper",
    preparing
      ? "以下概念由 Authority 单点编译进内核与投影。选择一个已注册概念即可替换；未选择的槽位保持不变，替换会以新概念重放已接受的编成命令。"
      : "概念已在开战时冻结；此处展示当前对局概念与其编译签名。"
  ));
  const ids = getState()?.concepts?.ids ?? {};
  const signatures = getState()?.concepts?.signatures ?? {};
  const grid = el("div", "concept-grid");
  for (const slot of CONCEPT_SLOTS) {
    const card = el("div", "concept-card");
    const head = el("div", "concept-card-head");
    head.appendChild(el("strong", "", `${slot.label}（${slot.id}）`));
    const currentId = ids[slot.id] ?? "—";
    head.appendChild(el("span", "badge", currentId));
    card.appendChild(head);
    const descriptor = conceptDescriptor(slot.id, currentId);
    card.appendChild(el("div", "loadout-sub", descriptor?.description ?? "当前概念由对局配置注入。"));
    const capabilities = descriptor?.capabilities ?? [];
    if (capabilities.length) {
      const capabilityDetails = el("details", "detail-disclosure");
      capabilityDetails.appendChild(el("summary", "", `能力与迁移 · ${capabilities.length} 项`));
      const capabilityList = el("ul", "concept-capabilities");
      for (const capability of capabilities) capabilityList.appendChild(el("li", "", capability));
      capabilityDetails.appendChild(capabilityList);
      card.appendChild(capabilityDetails);
    }
    if (preparing) {
      const options = conceptOptions(slot.id);
      if (options.length > 1) {
        const selectWrap = el("label", "loadout-sub");
        selectWrap.appendChild(document.createTextNode("选择概念"));
        const select = el("select");
        for (const option of options) {
          const node = el("option", "", `${option.name}（${option.id}）`);
          node.value = option.id;
          node.selected = option.id === currentId;
          select.appendChild(node);
        }
        select.addEventListener("change", () => {
          if (select.value !== currentId) void submitConceptSelection(slot.id, select.value);
        });
        select.disabled = isBusy();
        selectWrap.appendChild(select);
        card.appendChild(selectWrap);
      }
    }
    const signatureDetails = el("details", "detail-disclosure");
    signatureDetails.appendChild(el("summary", "", "查看编译签名"));
    signatureDetails.appendChild(el("div", "concept-signature", signatures[slot.id] ?? "—"));
    card.appendChild(signatureDetails);
    grid.appendChild(card);
  }
  box.appendChild(grid);
  return box;
}

function renderPrototypeCatalog(prep) {
  const prototypeCatalogFilters = getPrototypeCatalogFilters();
  const box = el("section", "concept-panel");
  box.appendChild(el("h3", "", "只读原型目录"));
  box.appendChild(el("p", "helper", "以下均为共享模板定义，不是个体。个体在「个体与组成」中创建并持有自己的装备、技能实例与组成关系。"));

  const groups = [
    { id: "roles", title: "角色原型", items: prep.roles ?? [], describe: role => `${role.name} · 生命 ${role.maxHp} · 基础节拍 ${role.baseTick} · ${role.world ? "有资源域" : "无资源域"}` },
    { id: "weapons", title: "武器面板", items: prep.weapons ?? [], describe: weapon => `${weapon.name} · ${weapon.category} · 面板 ${(weapon.damagePanel ?? []).map(c => `${prepChannelName(c.channel)} ${c.amount}`).join(" + ")} · ${describeWeaponSemantics(weapon)} · ${weapon.hitCountInheritedFromCategory ? "段数继承类别默认" : "段数显式配置"} · ${weapon.segmentMultipliersInheritedFromCategory ? "倍率继承类别默认" : "倍率显式配置"}` },
    { id: "armors", title: "防具定义", items: prep.armors ?? [], describe: armor => `${armor.name} · 物理甲 ${armor.physicalArmor} · 魔法甲 ${armor.magicArmor} · 抗性 ${(armor.channelResistances ?? []).map(entry => `${prepChannelName(entry.channel)} +${(entry.bonusBasisPoints / 100).toFixed(0)}%`).join("、") || "无"}` },
    { id: "skills", title: "技能定义", items: prep.skills ?? [], describe: skill => `${skill.name} · ${skill.category} · ${prepSkillLevelsText(skill)}` },
    { id: "producers", title: "生产器模板", items: prep.producers ?? [], describe: producer => `周期 ${producer.intervalTicks} tick · 产量 ${producer.amountPerCycle} · 缓冲 ${producer.bufferCapacity} · ${producerOutputLabel(producer.outputKind)} · 形状 ${prepShapeName(prep, producer.shape)} · 液性 ${prepLiquidName(producer.liquid)}` },
    { id: "workbenches", title: "工作台模板", items: prep.workbenches ?? [], describe: bench => `槽位 ${bench.slot} · 罐容量 ${bench.jarCapacity} · 液容量 ${bench.liquidCapacity} · 主形状 [${(bench.mainShapes ?? []).map(shape => prepShapeName(prep, shape)).join(", ")}] · 额外形状 [${(bench.extraShapes ?? []).map(shape => prepShapeName(prep, shape)).join(", ")}] · 可接受液 [${(bench.acceptedLiquids ?? []).map(prepLiquidName).join(", ")}]` },
    { id: "orders", title: "订单 A/B 预设", items: prep.orders ?? [], describe: order => `订单类型 ${order.type === 0 || order.type === "A" ? "A" : "B"}` },
  ];
  const totalTemplates = groups.reduce((sum, group) => sum + group.items.length, 0);
  const tools = el("div", "catalog-tools");
  const searchLabel = document.createElement("label");
  searchLabel.className = "catalog-search";
  const searchCaption = el("span", "sr-only", "搜索只读原型");
  const search = document.createElement("input");
  search.type = "search";
  search.placeholder = "搜索名称、模板 ID、属性…";
  search.autocomplete = "off";
  search.setAttribute("aria-label", "搜索只读原型");
  search.value = prototypeCatalogFilters.query;
  searchLabel.append(searchCaption, search);
  const categoryLabel = document.createElement("label");
  categoryLabel.className = "catalog-category";
  const category = document.createElement("select");
  category.setAttribute("aria-label", "原型类别");
  for (const optionData of [
    ["all", "全部类别"], ["roles", "角色原型"], ["weapons", "武器面板"],
    ["armors", "防具定义"], ["skills", "技能定义"], ["producers", "生产器模板"],
    ["workbenches", "工作台模板"], ["orders", "订单预设"],
  ]) {
    const option = document.createElement("option");
    option.value = optionData[0];
    option.textContent = optionData[1];
    category.appendChild(option);
  }
  category.value = prototypeCatalogFilters.category;
  categoryLabel.appendChild(category);
  tools.append(searchLabel, categoryLabel);
  box.appendChild(tools);

  const summary = el("p", "catalog-result-count", "");
  summary.setAttribute("aria-live", "polite");
  box.appendChild(summary);
  const results = el("div", "catalog-results");
  box.appendChild(results);

  const renderResults = () => {
    const query = prototypeCatalogFilters.query.trim().toLocaleLowerCase();
    results.replaceChildren();
    let shown = 0;
    for (const group of groups) {
      if (prototypeCatalogFilters.category !== "all" && prototypeCatalogFilters.category !== group.id) continue;
      const matches = group.items.filter(item => {
        if (!query) return true;
        const description = group.describe(item);
        const identity = item.id ?? item.definitionId ?? "";
        return `${description} ${identity}`.toLocaleLowerCase().includes(query);
      });
      if (!matches.length) continue;
      shown += matches.length;
      const section = el("div", "loadout-section");
      section.appendChild(el("strong", "", `${group.title}（${matches.length}）`));
      for (const item of matches) {
        const card = el("div", "catalog-card");
        card.appendChild(el("div", "", group.describe(item)));
        const identity = el("details", "detail-disclosure");
        identity.appendChild(el("summary", "", "模板身份"));
        identity.appendChild(el("code", "loadout-detail", item.id ?? item.definitionId ?? "—"));
        card.appendChild(identity);
        section.appendChild(card);
      }
      results.appendChild(section);
    }
    const scope = prototypeCatalogFilters.category === "all" ? "全部类别" : category.options[category.selectedIndex]?.textContent ?? "所选类别";
    summary.textContent = `显示 ${shown} / ${totalTemplates} 个模板 · ${scope}`;
    if (!shown) results.appendChild(el("div", "loadout-empty", "没有匹配的原型。请尝试其他关键词或切换类别。"));
  };
  search.addEventListener("input", () => {
    prototypeCatalogFilters.query = search.value;
    renderResults();
  });
  category.addEventListener("change", () => {
    prototypeCatalogFilters.category = category.value;
    renderResults();
  });
  renderResults();
  return box;
}

function renderPreparation() {
  const publicViewButton = $("togglePublicViewBtn");
  if (publicViewButton) publicViewButton.hidden = true;
  const root = $("prepRoot");
  root.replaceChildren();
  showPrepSurface(getState().seed);
  const prep = getState().preparation;
  const view = prep?.view;
  if (!view) {
    root.appendChild(el("div", "prep-notice", "准备状态缺失，无法继续。"));
    return;
  }
  const stage = view.stage;
  const seat = view.actingSeat ?? null;
  const preparing = seat === "Player0" || seat === "Player1";
  const seatNumber = seat === "Player0" ? 0 : seat === "Player1" ? 1 : null;
  const seatCapacity = battlefieldSeatPositions(view.battlefield, seatNumber ?? 0).length;
  const maxUnits = view.maxUnitsPerSide;

  const head = el("div", "prep-head");
  const heading = el("div");
  heading.appendChild(el("h2", "", preparing ? `${seatDisplayName(seat)} · 个体与概念编排` : "双方阵容已翻开"));
  heading.appendChild(el(
    "div", "prep-sub",
    preparing
      ? `准备协议节点 ${view.protocolId ?? "—"} · 从己方角色个体库安排 1..${maxUnits} 名角色上场；身份、组成、部署与概念各自成区，空组成与缺席资源域均为合法态。`
      : "双方均已锁定并公开阵容。备用武器、技能配置与私有编成不再显示；整备已冻结并编译进真实战斗。"
  ));
  head.appendChild(heading);
  const pills = el("div", "prep-pills");
  pills.appendChild(el("span", "prep-pill " + (view.player0Locked ? "on p0" : "p0"), `玩家一：${view.player0Locked ? "已锁定" : "未锁定"}`));
  pills.appendChild(el("span", "prep-pill " + (view.player1Locked ? "on p1" : "p1"), `玩家二：${view.player1Locked ? "已锁定" : "未锁定"}`));
  pills.appendChild(el("span", "prep-pill", `协议 ${view.protocolId ?? "—"}`));
  pills.appendChild(el("span", "prep-pill", `修订 ${view.revision}`));
  head.appendChild(pills);
  root.appendChild(head);
  if (getPrepNotice()) root.appendChild(el("div", "prep-notice", getPrepNotice()));

  if (preparing) {
    const slots = [...(view.draftSlots ?? [])].sort((a, b) => a.slotIndex - b.slotIndex);
    ensurePrepEditing(slots, seatNumber, prep, view.battlefield);
    const savedSlots = slots.filter((slot) => !!slot.roleId);
    const count = savedSlots.length;
    const banner = el("div", "prep-banner prep-roster-bar");
    const otherSeat = seat === "Player0" ? "Player1" : "Player0";
    const isInitialSeat = seat === view.initialActingSeat;
    banner.appendChild(el("span", "", isInitialSeat
      ? `${seatDisplayName(seat)}是当前准备协议的首个编成席位；锁定后按协议交接给下一席。己方阵地节点 ${seatCapacity} 个，当前部署 ${count} / ${maxUnits}。`
      : `${seatDisplayName(seat)}正在按准备协议完成编成；${seatDisplayName(otherSeat)}的角色、武器、整备与备用信息不会出现在本屏。己方阵地节点 ${seatCapacity} 个，当前部署 ${count} / ${maxUnits}。`));
    const countControls = el("div", "slot-controls");
    const minus = button("− 减少一人", () => {
      if (savedSlots.length <= 1) { setPrepNotice("每方至少上场 1 人。"); render(); return; }
      const last = [...savedSlots].sort((a, b) => a.slotIndex - b.slotIndex).at(-1);
      delete getPrepEditing()[last.slotIndex];
      submitPreparation({ operation: "ClearSlot", revision: view.revision, slotIndex: last.slotIndex });
    }, "secondary small");
    minus.disabled = count <= 1 || isBusy();
    const plus = button("＋ 增加一人", () => {
      if (count >= maxUnits) { setPrepNotice("已达到本局容量上限。"); render(); return; }
      const target = slots.find((slot) => !slot.roleId && getPrepEditing()[slot.slotIndex]);
      setPrepNotice(target ? `请填写槽位 ${target.slotIndex + 1}：选择角色并保存即可增加一人。` : "请填写下一个空槽位后保存。");
      render();
      if (target) $("prepRoot").querySelector(`.roster-slot:nth-child(${target.slotIndex + 1})`)?.scrollIntoView({ behavior: "smooth", block: "start" });
    }, "secondary small");
    plus.disabled = count >= maxUnits || isBusy();
    countControls.appendChild(minus);
    countControls.appendChild(plus);
    banner.appendChild(countControls);
    root.appendChild(banner);
    const tabs = [
      { id: "collection", label: "我的角色个体库", note: "角色个体跨对局保留，只绑定只读原型；装备、技能实例与模块组成由个体自身持有。" },
      { id: "individuals", label: "个体与组成", note: "先确认角色个体与只读原型，再在独立子面板编辑其武器、防具、技能实例与资源模块组成；空组成均为合法态。" },
      { id: "deployment", label: "部署与阵位", note: "把已编排的角色个体部署到阵地节点。节点拓扑、邻接与占用独立于个体，支持非对称阵地。" },
      { id: "concepts", label: "环境与规则概念", note: "场地、阶段图、节奏、可见性、规则集与准备协议各自成区；可单点替换已注册概念，显示编译签名。" },
      { id: "prototypes", label: "只读原型目录", note: "共享模板定义，不是个体；个体在「我的角色个体库」创建并持有自己的组成关系。" },
    ];
    const nav = el("nav", "prep-workbench-nav");
    nav.setAttribute("aria-label", "编排与概念工作区");
    for (const tab of tabs) {
      const control = button(tab.label, () => { setPrepActiveTab(tab.id); render(); },
        "prep-workbench-tab" + (getPrepActiveTab() === tab.id ? " active" : ""));
      control.setAttribute("aria-current", getPrepActiveTab() === tab.id ? "page" : "false");
      nav.appendChild(control);
    }
    root.appendChild(nav);
    const activeDescription = tabs.find((tab) => tab.id === getPrepActiveTab()) ?? tabs[0];
    root.appendChild(el("div", "prep-workbench-description", activeDescription.note));
    if (getPrepActiveTab() === "collection") {
      root.appendChild(buildCharacterCollectionPanel(prep));
    } else if (getPrepActiveTab() === "concepts") {
      root.appendChild(renderConceptPanel(view, preparing));
    } else if (getPrepActiveTab() === "prototypes") {
      root.appendChild(renderPrototypeCatalog(prep));
    } else if (getPrepActiveTab() === "deployment") {
      root.appendChild(buildFormationMap(view, seatNumber));
      const grid = el("div", "prep-grid");
      for (const slot of slots) grid.appendChild(buildFormationSlot(slot, seatNumber, prep, view));
      root.appendChild(grid);
    } else {
      const compositionTabs = [
        { id: "identity", label: "身份与原型" },
        { id: "armor", label: "防具组成" },
        { id: "weapons", label: "武器组成" },
        { id: "resources", label: "资源模块" },
        { id: "skills", label: "技能与订单" },
      ];
      const subNav = el("nav", "prep-workbench-nav composition-nav");
      subNav.setAttribute("aria-label", "个体组成子面板");
      for (const tab of compositionTabs) {
        const control = button(tab.label, () => { setPrepCompositionSubTab(tab.id); render(); },
          "prep-workbench-tab" + (getPrepCompositionSubTab() === tab.id ? " active" : ""));
        control.setAttribute("aria-current", getPrepCompositionSubTab() === tab.id ? "page" : "false");
        subNav.appendChild(control);
      }
      root.appendChild(subNav);
      const grid = el("div", "prep-grid");
      for (const slot of slots) {
        grid.appendChild(buildDraftSlot(slot, seatNumber, prep, view, getPrepCompositionSubTab()));
      }
      root.appendChild(grid);
    }

    const actions = el("div", "prep-actions");
    const unplacedCount = savedSlots.filter(slot => slot.cell == null).length;
    const lock = button(
      `锁定${seatDisplayName(seat)}阵容`,
      () => submitPreparation({ operation: "Lock", revision: view.revision }), "order"
    );
    lock.disabled = count < 1 || count > maxUnits || unplacedCount > 0;
    actions.appendChild(lock);
    actions.appendChild(el("p", "hint", count < 1
      ? "请至少部署一名角色；空槽位可以不使用。"
      : unplacedCount > 0
        ? `已部署 ${count} 名角色；还有 ${unplacedCount} 名角色未安排阵地节点。请先打开「部署与阵位」并为每名角色选择一个节点。`
        : `已部署 ${count} 名角色，且全部完成站位；锁定后角色组成与阵位一并冻结。双方锁定前不会开始战斗。`));
    root.appendChild(actions);
    return;
  }

  if (view.canStartBattle) {
    const revealed = view.revealedSlots ?? [];
    root.appendChild(el("div", "prep-banner warm", `双方阵容已公开，共 ${revealed.length} 名真实单位。由准备协议首席席位确认后，Authority 将一次性编译独立角色域（含已配置模块与订单技能），再经普通意图开始战斗。`));
    root.appendChild(renderConceptPanel(view, false));
    for (const side of ["Player0", "Player1"]) {
      root.appendChild(el("h3", "reveal-seat-title " + (side === "Player0" ? "p0" : "p1"), `${seatDisplayName(side)} · 公开阵容`));
      const grid = el("div", "prep-grid");
      const list = revealed.filter((slot) => slot.seat === side).sort((a, b) => a.slotIndex - b.slotIndex);
      for (const slot of list) {
        const card = el("div", "reveal-card");
        card.appendChild(el("h4", "", slot.roleName ?? slot.roleId));
        card.appendChild(el("div", "", `部署槽位 ${slot.slotIndex + 1} · 角色个体 ${slot.characterInstanceId ?? slot.roleInstanceId ?? "—"} · 单位 #${slot.unitId}`));
        card.appendChild(el("div", "", `阵地节点 ${slot.cell}`));
        card.appendChild(slot.currentWeaponId
          ? el("div", "", `当前武器：${slot.currentWeaponName ?? slot.currentWeaponId}`)
          : absentBox("徒手：当前武器槽为空（合法态）"));
        card.appendChild(el("div", "role-skill-hint", "备用武器、订单技能与模块配置已随本次编译冻结；仅公开面见之后战场，私有面见拥有者视图。"));
        grid.appendChild(card);
      }
      root.appendChild(grid);
    }
    const actions = el("div", "prep-actions");
    const confirmer = view.initialActingSeat ? seatDisplayName(view.initialActingSeat) : "协议指定席位";
    const start = button(`${confirmer}已确认 · 开始真实战斗`, () => submitPreparation({ operation: "BeginBattle", revision: view.revision }), "order");
    start.disabled = !view.canStartBattle;
    actions.appendChild(start);
    actions.appendChild(el("p", "hint", "开战后编成、整备与概念选择均不可再改；此时进入对局阶段图。"));
    root.appendChild(actions);
    return;
  }
  root.appendChild(el("div", "prep-notice", `未识别的准备协议节点：${stage}`));
}

  return { renderConceptPanel, renderPrototypeCatalog, renderPreparation, renderHandoff, buildFormationMap, buildFormationSlot, prepSelect, prepNumber, prepCheck, prepShapeChecks, prepLibraryAdd, prepProducerWire, prepWorkbenchWire, absentBox, battlefieldSeatPositions, battlefieldDefaultCell, prepEditorFromSlot, ensurePrepEditing, startEditingSlot, prepSeatSkillInventory, prepLoadoutSummary, prepWeaponDefinition, prepExclusiveSkillRoles, prepExclusiveRoleNames, prepExclusiveSkillsForRole };
}
