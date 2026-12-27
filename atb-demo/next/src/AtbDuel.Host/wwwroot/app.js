"use strict";

const API = {
  meta: "/api/meta",
  state: "/api/state",
  newGame: "/api/new",
  intent: "/api/intent",
  draft: "/api/draft",
  preparation: "/api/preparation",
  concepts: "/api/concepts",
  createCharacter: "/api/collection/create",
  updateCharacterProfile: "/api/collection/profile",
  transferCharacter: "/api/collection/transfer",
  createWeaponInstance: "/api/collection/weapon/create",
  deleteWeaponInstance: "/api/collection/weapon/delete",
  updateWeaponProfile: "/api/collection/weapon/profile",
  createArmorInstance: "/api/collection/armor/create",
  deleteArmorInstance: "/api/collection/armor/delete",
  updateArmorProfile: "/api/collection/armor/profile",
  createSkillInstance: "/api/collection/skill/create",
  deleteSkillInstance: "/api/collection/skill/delete",
  transferSkillInstance: "/api/collection/skill/transfer",
  replay: "/api/replay",
  handoff: "/api/handoff",
  exportTranscript: "/api/session/export",
  importTranscript: "/api/session/import",
};

const EVENT_LABELS = {
  RoundStarted: "回合开始",
  TickAdvanced: "时间推进",
  ReadySelected: "就绪选择",
  PendingCancelled: "待行动取消",
  ActionConsumed: "行动消耗",
  ActionStepExecuted: "行动步骤",
  ActionSkipped: "行动跳过",
  DamageDealt: "伤害",
  Healed: "治疗",
  UnitDied: "单位倒下",
  UnitsSwapped: "换位",
  UnitMoved: "移动到空位",
  WeaponSwitched: "切换武器",
  WeaponConsumed: "武器消耗",
  OrderActionResolved: "订单行动",
  OrderStageReached: "订单阶段",
  AssemblyChanged: "装配变化",
  RoundEnded: "回合结束",
  UnitRemoved: "单位离场",
  UnitAdvanced: "单位前移",
  GameEnded: "对局结束",
};

const STATUS_LABELS = {
  Setup: "准备",
  Active: "进行中",
  Paused: "暂停",
  Completed: "已结束",
  Closed: "已关闭",
  Faulted: "故障隔离",
};

const MODULE_KINDS = { Producer: "生产器", Workbench: "工作台", Order: "订单" };

const DRAFT_REJECT_LABELS = {
  SessionNotActive: "会话不在可行动状态",
  NoPendingActor: "当前没有待行动单位",
  NotYourTurn: "还没有轮到你",
  DraftNotOpen: "草稿不存在或已失效",
  DraftNotOwned: "这不是你的草稿",
  InvalidDepth: "回退位置无效",
  MalformedStep: "行动步骤无效",
  SeatNotBound: "座位未绑定",
  NotAuthorized: "未授权这样做",
  MalformedRequest: "草稿请求格式无效",
  UnknownOperation: "未知的草稿操作",
  EmptyDraft: "空草稿不能确认",
};

let state = null;
let busy = false;
let apiVersion = "-";
let lastSeed = null;
let handoff = null;
let prepNotice = "";
let prototypeCatalogFilters = { query: "", category: "all" };
let prepActiveTab = "individuals";
let prepCompositionSubTab = "identity";
let battleActiveTab = "battle";
let conceptCatalog = [];
let prepEditing = {};
let formationEditing = {};
let orderTargets = {};
let skillTargets = {};
let replayDocument = null;
let metaInfo = null;
let publicViewMode = false;

function isPublicView() {
  // 遥测投影已由 Host 按观察者范围裁剪，
  // 包括观战者。除视图标记和本地切换状态外，
  // 还应以该投影作为界面权限锁定的权威依据。
  return publicViewMode
    || state?.view?.viewer === "Spectator"
    || state?.telemetry?.viewer === "Spectator";
}

function sideName(side) {
  return side === "Player0" ? "玩家一" : side === "Player1" ? "玩家二" : String(side ?? "");
}

const EXECUTION_STATE_LABELS = ["已创建", "已锁罐", "就绪", "等待工作台", "作业中", "门控", "已交付", "已中止", "失败", "提交故障"];
const ORDER_STAGE_LABELS = {
  Created: "已创建",
  Locked: "已锁罐",
  Ready: "就绪",
  WaitingBench: "等待工作台",
  Operating: "作业中",
  Gate: "门控",
  Delivered: "已交付",
  Aborted: "已中止",
  Failed: "失败",
  Faulted: "提交故障",
};

function orderStageLabel(value) {
  if (value == null || value === "") return "-";
  return ORDER_STAGE_LABELS[value] ?? String(value);
}

function metaModeText() {
  if (!metaInfo) return "-";
  return metaInfo.hotSeat ? "双人热座战斗" : "PvE（对手 AI）";
}

function updateMetaDisplay() {
  const content = $("metaContent");
  const mode = $("metaMode");
  if (content) content.textContent = metaInfo?.content?.contentVersion ?? "-";
  if (mode) {
    mode.textContent = metaModeText();
    mode.className = "pill accent" + (!metaInfo ? "" : metaInfo.hotSeat ? " hot" : " pve");
    if (metaInfo) {
      mode.title = [metaInfo.title, metaInfo.scenario, metaInfo.note].filter(Boolean).join(" · ");
    }
  }
  updateConceptPill();
}

const CONCEPT_SLOTS = [
  { id: "battlefield", label: "场地", field: "battlefield" },
  { id: "phaseGraph", label: "阶段图", field: "phaseGraph" },
  { id: "tempo", label: "节奏", field: "tempo" },
  { id: "visibility", label: "可见性", field: "visibility" },
  { id: "ruleSet", label: "规则策略集", field: "ruleSet" },
  { id: "protocol", label: "准备协议", field: "protocol" },
];

function conceptOptions(slot) {
  return conceptCatalog.filter((item) => item.slot === slot);
}

function conceptDescriptor(slot, id) {
  return conceptOptions(slot).find((item) => item.id === id) ?? null;
}

function updateConceptPill() {
  const pill = $("conceptPill");
  if (!pill) return;
  const ids = state?.concepts?.ids;
  if (!ids) { pill.textContent = "概念 —"; return; }
  const parts = ["battlefield", "phaseGraph", "ruleSet"].map((slot) => {
    const label = CONCEPT_SLOTS.find((item) => item.id === slot)?.label ?? slot;
    return `${label}:${ids[slot] ?? "—"}`;
  });
  pill.textContent = `概念 ${parts.join(" · ")}`;
  pill.title = Object.entries(state?.concepts?.signatures ?? {})
    .map(([slot, signature]) => `${CONCEPT_SLOTS.find((item) => item.id === slot)?.label ?? slot} (${slot}): ${signature}`)
    .join("\n");
}

function queuePreparationHandoff(seat, fromSeat, seed, purpose = "draft") {
  handoff = { seat, fromSeat, seed, purpose };
  state = null;
  prepEditing = {};
  formationEditing = {};
  prepActiveTab = "collection";
  prepCompositionSubTab = "identity";
  orderTargets = {};
  skillTargets = {};
  prepNotice = "";
}

async function submitConceptSelection(slot, id) {
  if (busy || !state?.preparation) return;
  const previousActingSeat = state.preparation.view?.actingSeat ?? null;
  busy = true;
  try {
    const payload = { revision: state.preparation.view.revision, [slot]: id };
    const result = await requestJson(API.concepts, payload);
    if (!result.accepted) {
      prepNotice = `概念替换未接受：${result.reject ?? "未知原因"}`;
      busy = false;
      render();
      return;
    }
    state = result.state;
    prepEditing = {};
    formationEditing = {};
    orderTargets = {};
    skillTargets = {};
    prepNotice = "";
    busy = false;
    const nextActingSeat = state?.preparation?.view?.actingSeat ?? null;
    if (slot === "protocol" && previousActingSeat && nextActingSeat && nextActingSeat !== previousActingSeat) {
      queuePreparationHandoff(nextActingSeat, previousActingSeat, state.seed, "draft");
      render();
      return;
    }
    render();
    setNotice(`已切换${CONCEPT_SLOTS.find((item) => item.id === slot)?.label ?? slot}概念：${id}`, true);
  } catch (error) {
    busy = false;
    prepNotice = "概念替换失败：" + error.message;
    render();
  }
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
  const ids = state?.concepts?.ids ?? {};
  const signatures = state?.concepts?.signatures ?? {};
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
        select.disabled = busy;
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
  const box = el("section", "concept-panel");
  box.appendChild(el("h3", "", "只读原型目录"));
  box.appendChild(el("p", "helper", "以下均为共享模板定义，不是个体。个体在「个体与组成」中创建并持有自己的装备、技能实例与组成关系。"));

  const groups = [
    { id: "roles", title: "角色原型", items: prep.roles ?? [], describe: role => `${role.name} · 生命 ${role.maxHp} · 基础节拍 ${role.baseTick} · ${role.world ? "有资源域" : "无资源域"}` },
    { id: "weapons", title: "武器面板", items: prep.weapons ?? [], describe: weapon => `${weapon.name} · ${weapon.category} · 面板 ${(weapon.damagePanel ?? []).map(c => `${prepChannelName(c.channel)} ${c.amount}`).join(" + ")}` },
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

function liquidLabel(value) {
  return value === 1 ? "阴液" : value === 2 ? "阳液" : "无液";
}

function producerOutputLabel(value) {
  return value === 2 || value === "EmptyJar" ? "空罐" : value === 1 || value === "Jar" ? "预装罐" : "散装液";
}

function capacityLabel(value) {
  return value === 2147483647 ? "∞（未设限）" : String(value);
}

const PREP_REJECT_LABELS = {
  None: "无",
  NotCurrentSeat: "现在不是这个席位的编成阶段",
  RosterLocked: "阵容已经锁定",
  NotReady: "还未满足开战条件",
  InvalidSlot: "槽位无效",
  UnknownRole: "角色不存在",
  UnknownWeapon: "武器不存在",
  UnknownCharacter: "找不到该角色个体或它不属于当前玩家",
  DuplicateCharacter: "同一个角色个体不能在本局重复上场",
  CharacterRoleMismatch: "角色个体与所选角色模板不匹配",
  DuplicateWeapon: "当前武器与备用武器必须使用两个不同的武器个体",
  SkillNotFound: "找不到该技能实例",
  SkillKindMismatch: "技能类型与技能槽不匹配",
  ExclusiveSkillMismatch: "技能定义带有角色专属标签；该标签不构成配置限制",
  OrderBelowMinimumTier: "订单需求未达到技能最低触发等级（仅影响运行时触发）",
  OrderLiquidMismatch: "订单需求液性与当前资源域不匹配（运行时无法交付）",
  SkillSlotCapacityExceeded: "技能槽容量不足",
  SkillAlreadyInstalled: "同一技能实例不能重复安装到多个槽位",
  CellOutOfRange: "格位超出本席范围",
  CellOccupied: "格位已被本席其他单位占用",
  PositionUnassigned: "有参战角色尚未安排战场位置",
  IncompleteRoster: "至少需要一名角色才能锁定",
  StaleRevision: "编成状态已变化，请按最新显示重试",
  AlreadyConsumed: "编成已经用于本局，不能再修改",
  InvalidLoadout: "整备结构无法解析：请检查模块定义引用、实例身份及物理槽位数量",
};

const $ = (id) => document.getElementById(id);

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = String(text);
  return node;
}

function button(label, onClick, className) {
  const node = el("button", className || "", label);
  node.type = "button";
  node.addEventListener("click", onClick);
  return node;
}

function setNotice(message, ok = false) {
  const box = $("notice");
  if (!box) return;
  if (!message) {
    box.className = "toast hidden";
    box.textContent = "";
    return;
  }
  box.textContent = message;
  box.className = "toast" + (ok ? " ok" : "");
  box.classList.remove("hidden");
  clearTimeout(setNotice._timer);
  setNotice._timer = setTimeout(() => {
    if (box.textContent === message) box.className = "toast hidden";
  }, ok ? 3200 : 5600);
}

async function requestJson(url, body) {
  const response = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body ?? {}),
  });
  if (!response.ok) {
    throw new Error("HTTP " + response.status);
  }
  return response.json();
}

async function fetchReadOnlyReplay() {
  const response = await fetch(API.replay);
  if (response.ok) return response.json();
  let detail = "HTTP " + response.status;
  try {
    const error = await response.json();
    if (error?.error) detail += " · " + error.error;
  } catch {
    // 保留仅包含状态信息的错误提示。
  }
  throw new Error(detail);
}

function downloadReplay(documentValue) {
  const blob = new Blob([JSON.stringify(documentValue, null, 2)], { type: "application/json;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = `atb-duel-readonly-replay-seed-${state?.seed ?? "unknown"}.json`;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

async function exportReadOnlyReplay() {
  try {
    const exported = await fetchReadOnlyReplay();
    downloadReplay(exported);
    setNotice("已下载只读回放 JSON（仅查看，不含导入入口）。", true);
  } catch (error) {
    setNotice("导出只读回放失败：" + error.message);
  }
}

async function handoffSeat() {
  if (busy || publicViewMode) return;
  busy = true;
  try {
    const next = await requestJson(API.handoff, {});
    state = next;
    lastSeed = state.seed ?? lastSeed;
    setNotice("");
    render();
  } catch (error) {
    setNotice("交接失败：" + error.message);
  } finally {
    busy = false;
    updateBattleControls();
  }
}

async function submitIntent(payload) {
  if (busy || isPublicView()) return;
  busy = true;
  try {
    const result = await requestJson(API.intent, payload);
    state = result.state;
    render();
    if (!result.ack.accepted) {
      const reject = result.ack.reject ? String(result.ack.reject) : "Rejected";
      const action = result.ack.actionReject
        ? ` / ${result.ack.actionReject.code}${
            result.ack.actionReject.stepIndex >= 0 ? `（步骤 ${result.ack.actionReject.stepIndex + 1}）` : ""
          }`
        : "";
      setNotice(`意图被拒绝：${reject}${action}`);
    } else {
      setNotice("");
    }
  } catch (error) {
    setNotice("请求失败：" + error.message);
  } finally {
    busy = false;
    updateBattleControls();
  }
}

function rejectDescription(reject, actionReject) {
  const rejectText = reject ? String(reject) : "Rejected";
  if (!actionReject) return rejectText;
  const step = actionReject.stepIndex >= 0 ? `（步骤 ${actionReject.stepIndex + 1}）` : "";
  return `${rejectText} / ${actionReject.code}${step}`;
}

async function submitDraft(payload) {
  if (busy || isPublicView()) return null;
  busy = true;
  try {
    const result = await requestJson(API.draft, payload);
    state = result.state;
    render();
    if (result.reject) {
      const label = DRAFT_REJECT_LABELS[result.reject] ?? String(result.reject);
      const action = result.actionReject?.code ? ` / ${rejectDescription(null, result.actionReject)}` : "";
      setNotice(`草稿被拒绝：${label}（${result.reject}）${action}`);
    } else if (result.ack && !result.ack.accepted) {
      setNotice(`确认被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}（草稿仍保留）`);
    } else if (!result.accepted) {
      setNotice(`草稿被拒绝：${rejectDescription(null, result.actionReject)}`);
    } else {
      setNotice("");
    }
    return result;
  } catch (error) {
    setNotice("草稿请求失败：" + error.message);
    return null;
  } finally {
    busy = false;
    updateBattleControls();
  }
}

async function appendDraftStep(step) {
  if (busy) return;
  if (state?.draft) {
    await submitDraft({ operation: "AppendStep", draftId: state.draft.draftId, step });
    return;
  }
  const opened = await submitDraft({ operation: "Open" });
  if (!opened?.accepted || !opened.state?.draft) return;
  await submitDraft({ operation: "AppendStep", draftId: opened.state.draft.draftId, step });
}

async function rollbackDraft(depth) {
  if (busy || !state?.draft) return;
  await submitDraft({ operation: "Rollback", draftId: state.draft.draftId, depth });
}

async function cancelDraft() {
  if (busy || !state?.draft) return;
  await submitDraft({ operation: "Cancel", draftId: state.draft.draftId });
}

async function confirmDraft() {
  if (busy || !state?.draft) return;
  await submitDraft({ operation: "Confirm", draftId: state.draft.draftId });
}

function ownUnit(view = state?.view, unitId = null) {
  const units = view?.ownUnits ?? [];
  if (unitId != null) return units.find((u) => u.unitId === unitId) ?? null;
  const pending = units.find((u) => u.unitId === view?.battle?.pendingUnitId);
  return pending ?? units.find((u) => !u.dead) ?? units[0] ?? null;
}

function unitName(unitId) {
  const unit = (state?.view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  return unit?.roleName ?? (unit?.roleId ? `角色原型 ${unit.roleId}` : "未命名角色");
}

function unitRef(unitId) {
  const unit = (state?.view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  return `${unit?.roleName ?? (unit?.roleId ? `角色原型 ${unit.roleId}` : "单位")} · 单位号 ${unitId}`;
}

function formatDamageDetail(detail) {
  if (!detail || detail === "none") return detail || "—";
  return detail.split(";").map((part) => {
    const [channel, absorb, overflow, broke] = part.split(":");
    return `${prepChannelName(channel === "direct" ? "" : channel) || "直连"}:吸甲${absorb}/溢出${overflow}${broke === "1" ? "/破甲" : ""}`;
  }).join("；");
}

function formatEvent(event) {
  const parts = [];
  if (event.unitId != null) parts.push(unitRef(event.unitId));
  if (event.targetUnitId != null) parts.push(`→ ${unitRef(event.targetUnitId)}`);
  if (event.amount != null) parts.push(`数值 ${event.amount}`);
  if (event.beforeHp != null && event.afterHp != null) parts.push(`HP ${event.beforeHp}→${event.afterHp}`);
  if (event.fromCell != null && event.toCell != null) parts.push(`格位 ${event.fromCell}→${event.toCell}`);
  if (event.round != null) parts.push(`回合 ${event.round}`);
  if (event.worldTick != null) parts.push(`tick ${event.worldTick}`);
  if (event.actionId) parts.push(`动作 ${event.actionId}`);
  if (event.kind === "ActionStepExecuted" && event.detail) {
    parts.push(`锁槽 ${LOCK_SLOT_LABELS[event.detail] ?? event.detail}`);
  } else if (event.kind === "OrderStageReached") {
    parts.push(`阶段状态 ${orderStageLabel(event.outcome)}`);
  } else if (event.outcome) {
    parts.push(`结果 ${event.outcome}`);
  }
  if (event.kind === "DamageDealt" && event.detail) {
    parts.push(`承伤 ${formatDamageDetail(event.detail)}`);
  }
  if (event.orderId != null) parts.push(`订单 #${event.orderId}`);
  if (event.kind === "OrderActionResolved") {
    const owner = state?.view?.ownUnits?.find((unit) => unit.unitId === event.unitId);
    const readout = owner?.domain?.readouts?.find((item) => item.moduleId === event.orderId);
    if (readout?.skill) parts.push(`技能 ${readout.skill.name}`);
    if (event.outcome && event.outcome !== "Delivered") parts.push("未产生技能效果");
  }
  if (event.kind === "OrderStageReached") {
    if (event.schedulerTick != null) parts.push(`调度步 ${event.schedulerTick}`);
    if (event.stageIndex != null) parts.push(`阶段 ${event.stageIndex + 1} ${event.stageName ?? ""}${event.stageOk ? "（通过）" : "（未通过）"}`);
  }
  if (event.deliveredJars != null) parts.push(`交付 ${event.deliveredJars}/${event.totalJars ?? "?"}`);
  if (event.actualCost != null) parts.push(`实际消耗 ${event.actualCost}`);
  if (event.eventCount != null) parts.push(`宏内事件 ${event.eventCount}`);
  if (event.weaponId) parts.push(`武器 ${event.weaponId}`);
  if (event.otherWeaponId) parts.push(`备用 ${event.otherWeaponId}`);
  if (event.kind === "OrderActionResolved" && event.detail) {
    const failureLabels = {
      NotFeasible: "当前资源条件不可行",
      ReadoutStale: "订单读数已过期",
      ReadoutRequired: "缺少有效订单读数",
      Unavailable: "订单当前不可用",
      NotFound: "订单模块不存在",
      CharacterDomainUnavailable: "角色资源域不可用",
    };
    parts.push("执行原因 " + (failureLabels[event.detail] ?? event.detail));
  } else if (event.detail && event.kind !== "ActionStepExecuted") {
    const detailLabels = {
      RandomTie: "满格并列随机裁决",
      Order: "按行动条顺序",
      ExternalCommand: "外部指令",
      PendingActorChanged: "待行动者变化",
      ActionResolved: "行动结算",
      RoundStarted: "回合开始",
      TickAdvanced: "时间推进",
      UnitDied: "单位倒下",
      TargetChanged: "目标变化",
    };
    parts.push(detailLabels[event.detail] ?? event.detail);
  }
  if (event.rejectCode) parts.push(`拒绝 ${event.rejectCode}`);
  if (event.fromVersion != null && event.toVersion != null) parts.push(`版本 ${event.fromVersion}→${event.toVersion}`);
  if (event.causeSequence != null) parts.push(`起因 #${event.causeSequence}`);
  return parts.join(" · ");
}

function appendOwnDomains(root, view) {
  const units = [...(view.ownUnits ?? [])].sort((a, b) => a.unitId - b.unitId);
  if (!units.length) {
    root.appendChild(el("div", "muted", "无己方域投影。"));
    return;
  }
  for (const own of units) {
    const stateText = own.domain?.frozenReason === "unit-died"
      ? "已倒下（域冻结）"
      : own.domain?.frozen ? "已冻结"
        : own.unitId === view.battle.pendingUnitId ? "待行动" : "观察中";
    root.appendChild(
      el("div", "domain-unit-title", `单位 ${own.unitId} · ${unitName(own.unitId)} · ${stateText}`)
    );
    appendDomain(root, view, own);
  }
}

function appendDomain(root, view, own = ownUnit(view)) {
  if (!own) {
    root.appendChild(el("div", "muted", "无己方域投影。"));
    return;
  }
  const domain = own.domain;
  const rows = [
    ...(domain
      ? [
          ["域身份", `DomainId ${domain.domainId}（与单位身份对齐）`],
          ["装配版本", String(domain.assemblyVersion)],
          ["域内世界 tick", String(domain.lastWorldTick)],
          ["后端版本", String(domain.backendVersion)],
          ["冻结", domain.frozen ? `是（${domain.frozenReason ?? "-"}）` : "否"],
        ]
      : [["资源系统", "未启用（该角色没有资源域）"]]),
    ["角色实例", own.roleInstanceId ?? "—"],
    ["当前武器实例", `${own.currentWeaponId ? weaponName(own.currentWeaponId) : "无"} · ${own.currentWeaponInstanceId ?? "—"}`],
    ["备用武器实例", `${own.reserveWeaponId ? weaponName(own.reserveWeaponId) : "无"} · ${own.reserveWeaponInstanceId ?? "—"}`],
  ];
  for (const [label, value] of rows) {
    const row = el("div", "row");
    row.appendChild(el("span", "muted", label));
    row.appendChild(el("span", "", value));
    root.appendChild(row);
  }

  appendSkillSlotSummary(root, own);
  appendSkillInstanceCatalog(root, own);
  if (domain) {
    if (domain.world) {
      root.appendChild(el("div", "group-label", "四区资源流动 · 每只罐的身份 / 形状 / 液性"));
      appendResourceFlowBoard(root, domain.world);
    }

    root.appendChild(el("div", "group-label", "模块实例"));
    for (const module of domain.modules) {
      const row = el("div", "module");
      const left = el("span");
      left.appendChild(el("span", `dot ${module.installed && module.enabled ? "on" : "off"}`));
      left.appendChild(el("span", "", `${MODULE_KINDS[module.kind] ?? module.kind} · ${module.definitionId}`));
      row.appendChild(left);
      row.appendChild(el("span", "id", `#${module.moduleId}${module.installed && module.enabled ? "" : "（停用/未装）"}`));
      root.appendChild(row);
      const parameterText = describeModuleParameters(module);
      if (parameterText) root.appendChild(el("div", "detail-inline", parameterText));
    }

    root.appendChild(el("div", "group-label", "监视读数（派生缓存）"));
    if (!domain.readouts.length) {
      root.appendChild(el("div", "muted", "暂无读数。"));
    }
    for (const readout of domain.readouts) {
      const row = el("div", "module");
      row.appendChild(el("span", "", `订单 #${readout.moduleId}`));
      row.appendChild(
        el(
          "span",
          "id",
          readout.feasible
            ? `可行 · 总罐 ${readout.totalJars} · 预计成本 ${readout.plannerCost} · 令牌 ${readout.token}`
            : `不可行${readout.errorCode ? " · " + readout.errorCode : ""} · 令牌 ${readout.token}`
        )
      );
      root.appendChild(row);
      if (readout.skill) {
        root.appendChild(el("div", "order-skill-line", `技能：${describeOrderSkill(readout.skill)}`));
      } else {
        root.appendChild(el("div", "order-skill-line missing", "技能：未绑定（该订单不可执行）"));
      }
    }
    appendOrderStageSummary(root, domain);
  }
  appendProjectedDetails(root, own);
}

function appendSkillSlotSummary(root, own) {
  const allInstances = [
    ...(own.characterSkills ?? []),
    ...(own.currentWeaponSkills ?? []),
    ...(own.reserveWeaponSkills ?? []),
  ];
  const byId = new Map(allInstances.map(instance => [instance.id, instance]));
  const groups = [
    ["角色技能槽", own.characterSkillSlots ?? []],
    ["当前武器技能槽", own.currentWeaponSkillSlots ?? []],
    ["备用武器技能槽", own.reserveWeaponSkillSlots ?? []],
  ];
  root.appendChild(el("div", "group-label", "战斗个体技能槽（当前安装关系）"));
  for (const [label, slots] of groups) {
    const section = el("div", "skill-source-label", label);
    root.appendChild(section);
    if (!slots.length) {
      root.appendChild(el("div", "muted small", "没有配置技能容量槽。"));
      continue;
    }
    for (const slot of slots) {
      const skill = slot.installedSkillId ? byId.get(slot.installedSkillId) : null;
      const row = el("div", "module");
      row.appendChild(el("span", "", slot.id));
      row.appendChild(el("span", "id", skill
        ? `${skill.name} · ${skill.id}`
        : "空槽"));
      root.appendChild(row);
    }
  }
}

function appendSkillInstanceCatalog(root, own) {
  const sections = [
    { label: "角色技能（角色实例授予）", source: "角色技能", items: own.characterSkills ?? [] },
    { label: "当前武器技能（" + (own.currentWeaponId ? weaponName(own.currentWeaponId) : "无当前武器") + "）", source: "当前武器技能", items: own.currentWeaponSkills ?? [] },
    { label: "备用武器技能（" + (own.reserveWeaponId ? weaponName(own.reserveWeaponId) : "无备用武器") + "）", source: "备用武器技能 · 切换后可用", items: own.reserveWeaponSkills ?? [] },
  ];
  root.appendChild(el("div", "group-label", "技能实例与订单槽（真实拥有关系 · 只读）"));
  for (const section of sections) {
    root.appendChild(el("div", "skill-source-label", section.label));
    if (!section.items.length) { root.appendChild(el("div", "muted small", "当前来源没有安装技能实例。")); continue; }
    for (const instance of section.items) {
      const card = el("div", "skill-instance-card");
      card.appendChild(el("div", "skill-instance-title", instance.name));
      card.appendChild(el("div", "skill-instance-meta", section.source + " · " + instance.kind + " · 定义 " + instance.definitionId + " · 实例 " + instance.id));
      const orders = instance.orders ?? [];
      if (!orders.length) card.appendChild(el("div", "skill-plan-empty", "该技能实例的订单槽为空，因此当前不能触发技能效果。"));
      else for (const order of orders) {
        const reqs = (order.requirements ?? []).map((r) => `${prepShapeId(r.shape)}×${r.count}·${liquidLabel(r.liquid)}`).join("，");
        const levelText = order.resolvedLevel > 0
          ? `触发 Lv.${order.resolvedLevel} · ${order.resolvedEffect ? describeOrderSkill(order.resolvedEffect) : ""}`
          : "未达 Lv.1 门槛（不触发技能）";
        card.appendChild(el("div", "skill-plan-row", `订单 ${order.id}${order.enabled === false ? "（已停用）" : ""} · 需求 ${reqs} · 合计 ${order.totalJars} Jar · ${levelText}`));
      }
      root.appendChild(card);
    }
  }
}

function findSkillOrderInstance(view, instanceId, orderId) {
  for (const own of view?.ownUnits ?? []) {
    for (const instances of [own.characterSkills ?? [], own.currentWeaponSkills ?? [], own.reserveWeaponSkills ?? []]) {
      const instance = instances.find((item) => item.id === instanceId);
      const order = instance?.orders?.find((item) => item.id === orderId);
      if (order) return { instance, order };
    }
  }
  return null;
}
function appendOrderStageSummary(root, domain) {
  const executions = domain.world?.executions ?? [];
  const stageFacts = (domain.stateFacts ?? []).filter((fact) => fact.kind === "OrderStage");
  const transitions = (domain.domainEvents ?? []).filter((event) => event.kind === "OrderStageTransitioned");
  const completed = (domain.domainEvents ?? []).filter((event) => event.kind === "OrderMacroCompleted");
  if (!executions.length && !stageFacts.length && !transitions.length && !completed.length) return;

  root.appendChild(el("div", "group-label", "订单执行阶段（后端回传 → 内核事实/事件）"));

  for (const execution of executions) {
    const stateLabel = EXECUTION_STATE_LABELS[execution.state] ?? `状态 #${execution.state}`;
    const card = el("div", "exec-card");
    card.appendChild(
      el(
        "div",
        "exec-title",
        `执行 ${execution.handle}${execution.executionId != null ? ` → 订单 #${execution.executionId}` : ""} · ${stateLabel}`
      )
    );
    const ratio = execution.totalJars > 0 ? Math.max(0, Math.min(1, execution.deliveredJars / execution.totalJars)) : 0;
    const bar = el("div", "exec-bar");
    const fill = el("div", "exec-fill" + (execution.state === 6 ? " done" : ""));
    fill.style.width = `${Math.round(ratio * 100)}%`;
    bar.appendChild(fill);
    card.appendChild(bar);
    card.appendChild(
      el(
        "div",
        "exec-meta",
        `阶段 ${execution.stageIndex + 1} ${orderStageLabel(execution.stageName)}${execution.stageOk ? "（通过）" : "（未通过）"} · 交付 ${execution.deliveredJars}/${execution.totalJars} · 步数 ${execution.stepCount} · 宏内事件 ${execution.eventCount} · 实际消耗 ${execution.actualCost}`
      )
    );
    root.appendChild(card);
  }

  for (const fact of stageFacts) {
    const orderId = fact.subject.split("/order/").pop() ?? fact.subject;
    const stage = el("div", "stage-fact");
    stage.appendChild(el("b", "", `最新阶段事实 · 订单 #${orderId}`));
    stage.appendChild(
      el(
        "span",
        "",
        ` ${orderStageLabel(fact.stage)} · 阶段 ${(fact.stageIndex ?? 0) + 1} ${fact.stageName ?? "-"}${fact.stageOk ? "（通过）" : "（未通过）"} · 调度步 ${fact.schedulerTick ?? "-"}${fact.causeSequence != null ? ` · 起因流事件 #${fact.causeSequence}` : ""}`
      )
    );
    root.appendChild(stage);
  }

  if (transitions.length) {
    root.appendChild(el("div", "loadout-sub", `阶段迁移时间线（最近 ${Math.min(8, transitions.length)} / ${transitions.length} 条域事件）`));
    const timeline = el("ol", "stage-timeline");
    for (const event of transitions.slice(-8)) {
      const cause = event.causeSequence != null ? ` · 起因流事件 #${event.causeSequence}` : "";
      timeline.appendChild(
        el(
          "li",
          "",
          `模块 #${event.moduleId ?? "?"} → ${orderStageLabel(event.state)} · 阶段 ${(event.stageIndex ?? 0) + 1} ${event.stageName ?? "-"}${event.stageOk ? "（通过）" : "（未通过）"} · 调度步 ${event.schedulerTick ?? "-"} · 交付 ${event.deliveredJars ?? 0}/${event.totalJars ?? 0}${cause}`
        )
      );
    }
    root.appendChild(timeline);
  }

  if (completed.length) {
    const last = completed.at(-1);
    root.appendChild(
      el(
        "div",
        "stage-fact done",
        `订单宏完成 · 模块 #${last.moduleId ?? "?"} · 结果 ${last.detail ?? "?"} · 交付 ${last.deliveredJars ?? 0}/${last.totalJars ?? 0}${last.causeSequence != null ? ` · 起因流事件 #${last.causeSequence}` : ""}`
      )
    );
  }
}

function describeDamagePanel(weapon) {
  const components = weapon?.damagePanel ?? [];
  return components.length
    ? components.map((component) => `${prepChannelName(component.channel)} ${component.amount}`).join(" + ")
    : "未提供伤害面板";
}

function describeWeapon(weapon) {
  const mode = weapon.targetMode === "Group"
    ? `至多 ${weapon.maxTargets} 个目标`
    : weapon.targetMode === "Random"
      ? `随机 ${weapon.maxTargets} 个目标`
      : "单个目标";
  return `${weapon.id} · 类别 ${weapon.categoryId} · 伤害面板 ${describeDamagePanel(weapon)} · 段数 ${weapon.hitCount} · 物理系数 ${weapon.physicalCoefficientBasisPoints ?? 0}bp · 魔法系数 ${weapon.magicCoefficientBasisPoints ?? 0}bp · 射速修正 ${weapon.tickModifier} · 射程 ${weapon.range} · ${mode}`;
}

function describeModuleParameters(module) {
  if (module.producer) {
    const p = module.producer;
    const product = p.outputKind === 1 || p.outputKind === 2 ? `${producerOutputLabel(p.outputKind)} ${p.shape ?? "-"}` : producerOutputLabel(p.outputKind);
    const blocked = module.runtimeBlockReason ? ` · 运行受阻：${module.runtimeBlockReason}` : "";
    return `周期 ${p.intervalTicks} tick · 每周期产量 ${p.amountPerCycle} · 缓冲 ${p.buffered}/${p.bufferCapacity} · 已累计 ${p.elapsedTicks} tick · ${product} · 液性 ${liquidLabel(p.liquid)}${blocked}`;
  }
  if (module.workbench) {
    const w = module.workbench;
    const blocked = module.runtimeBlockReason ? ` · 运行受阻：${module.runtimeBlockReason}` : "";
    return `占槽 ${w.slot === 0 ? "主" : "副"} · 罐容量 ${w.jarCapacity} · 液容量 ${capacityLabel(w.liquidCapacity)} · 储液 ${liquidLabel(w.storedLiquidType)} ${w.storedLiquidCount} · 主形状 [${w.mainShapes.join(",")}] · 额外形状 [${w.extraShapes.join(",")}] · 可接受液 [${w.acceptedLiquids.map(liquidLabel).join(",")}] · 后端句柄 ${w.backendHandle ?? "-"}${blocked}`;
  }
  if (module.order) {
    const o = module.order;
    const requirements = o.requirements.map((r) => `${r.shape}×${r.count}`).join("、");
    return `订单类型 ${o.type === 0 ? "A" : "B"} · 需求 ${requirements}`;
  }
  return "";
}

function appendProjectedDetails(root, own) {
  if (own?.currentWeapon) root.appendChild(el("div", "order-skill-line", `当前武器参数：${describeWeapon(own.currentWeapon)}`));
  if (own?.reserveWeapon) root.appendChild(el("div", "order-skill-line", `备用武器参数：${describeWeapon(own.reserveWeapon)}`));
  appendOntologyDetails(root, own);
  appendResourceWorldDetails(root, own);
  appendExpectedResources(root, own?.domain?.readouts ?? []);
}

// 期望资源是领域监视器给出的只读预测，不属于已提交库存；与当前资源读数分开展示。
function appendExpectedResources(root, readouts) {
  for (const readout of readouts ?? []) {
    const expected = readout.expectedResource;
    if (!expected) continue;

    const details = el("details", "detail-disclosure expected-resource-disclosure");
    details.appendChild(el(
      "summary",
      "",
      `订单 #${readout.moduleId} 执行一次的资源预测 · 当前罐 ${expected.jarCount ?? 0}/${capacityLabel(expected.jarCapacity)} · 后端版本 v${expected.currentBackendVersion ?? 0} · 会话修订 ${expected.sessionRevision ?? 0}`
    ));

    const body = el("div", "detail-body");
    body.appendChild(el(
      "div",
      "detail-line",
      `订单未来液性增量 · 预计消耗 ${expected.liquidConsumed ?? 0} · 预计回收 ${expected.liquidRecovered ?? 0} · 预计转移 ${expected.liquidTransferred ?? 0}（预测值，不代表已提交库存）`
    ));
    body.appendChild(el("div", "detail-line small", "以下为预测基准的当前库存快照，执行后读数会重新计算："));
    for (const stock of expected.liquidStocks ?? []) {
      body.appendChild(el(
        "div",
        "detail-line small",
        `当前散装液 ${liquidLabel(stock.liquid)} · 存量 ${stock.count} · 可用 ${stock.availableCount}`
      ));
    }
    details.appendChild(body);
    root.appendChild(details);
  }
}

const STATE_FACT_KINDS = { Exists: "存在", Frozen: "冻结", Dead: "死亡", Lost: "来源丢失", OrderStage: "订单阶段" };
const REGISTRY_RECORD_KINDS = { Entity: "实体", ActionSlot: "行动槽", AbilitySource: "能力来源", OrderExecution: "订单实例" };
const DOMAIN_EVENT_KINDS = {
  ProducerProduced: "生产者产出",
  ResourceDelivered: "资源交付",
  ProducerDeliveryBlocked: "交付受阻",
  WorkbenchRuntimeBlocked: "工作台运行受阻",
  OrderMonitorRefreshed: "订单读数刷新",
  OrderStageTransitioned: "订单阶段迁移",
  OrderMacroCompleted: "订单宏完成",
  AssemblyChanged: "装配变更",
  DomainFrozen: "域冻结",
  ResourceTransferred: "资源转移",
};
const ABILITY_SOURCE_KINDS = { WeaponSkill: "武器技能", OrderSkill: "订单技能" };
const STATE_FACT_VISIBILITIES = { OwnerPrivate: "仅拥有者", Public: "公开" };

function appendCauseReference(root, sequence) {
  if (sequence == null) return;
  const link = button("定位起因事件 #" + sequence, () => focusEventRow(sequence), "cause-link");
  link.dataset.causeSequence = String(sequence);
  root.appendChild(link);
}

function appendOntologyDetails(root, own) {
  const facts = own?.domain?.stateFacts ?? [];
  const slots = own?.domain?.registeredSlots ?? [];
  const domainEvents = own?.domain?.domainEvents ?? [];
  if (!facts.length && !slots.length && !domainEvents.length) return;

  const details = el("details", "detail-disclosure ontology-disclosure");
  details.appendChild(el(
    "summary",
    "",
    "状态与因果（仅拥有者可见）· " + facts.length + " 项事实 · " + slots.length + " 项来源登记 · " + domainEvents.length + " 条领域事件"
  ));
  const body = el("div", "detail-body ontology-body");
  body.appendChild(el(
    "p",
    "ontology-intro",
    "这里记录的是拥有者域内的状态事实、能力来源与领域事件。每条事实分别说明当前状态、来源与成立原因；起因链接会定位到同一视角可见的事件，不通过序号缺口推断隐藏信息。"
  ));

  if (facts.length) {
    const section = el("section", "ontology-section");
    section.appendChild(el("h4", "ontology-section-title", "状态事实"));
    for (const fact of facts) {
      const kind = STATE_FACT_KINDS[fact.kind] ?? fact.kind;
      const visibility = STATE_FACT_VISIBILITIES[fact.visibility] ?? fact.visibility;
      const card = el("article", "ontology-card");
      const head = el("div", "ontology-card-head");
      head.appendChild(el("strong", "", kind));
      head.appendChild(el("span", "ontology-subject", fact.subject));
      head.appendChild(el("span", "badge " + (fact.visibility === "OwnerPrivate" ? "owner-only" : "success"), visibility));
      card.appendChild(head);

      const value = fact.kind === "OrderStage"
        ? "阶段 " + orderStageLabel(fact.stage) + " · 第 " + ((fact.stageIndex ?? 0) + 1) + " 阶段 " + (fact.stageName ?? "-") + (fact.stageOk ? "（通过）" : "（未通过）") + " · 调度步 " + (fact.schedulerTick ?? "-")
        : fact.value ? "当前成立" : "当前不成立";
      card.appendChild(el("div", "ontology-value", value));

      const provenance = el("div", "ontology-provenance");
      for (const [label, detail] of [
        ["事实来源", fact.source],
        ["成立原因", fact.reason],
        ["状态坐标", `修订 rev ${fact.revision} · tick ${fact.tick}`],
      ]) {
        const item = el("div", "ontology-provenance-item");
        item.appendChild(el("span", "ontology-provenance-label", label));
        item.appendChild(el("span", "ontology-provenance-value", detail ?? "—"));
        provenance.appendChild(item);
      }
      const cause = el("div", "ontology-provenance-item ontology-cause");
      cause.appendChild(el("span", "ontology-provenance-label", "上游因果"));
      if (fact.causeSequence != null) appendCauseReference(cause, fact.causeSequence);
      else cause.appendChild(el("span", "ontology-provenance-value", "未关联领域事件"));
      provenance.appendChild(cause);
      card.appendChild(provenance);
      section.appendChild(card);
    }
    body.appendChild(section);
  }

  if (slots.length) {
    const section = el("section", "ontology-section");
    section.appendChild(el("h4", "ontology-section-title", "实体与能力来源"));
    for (const slot of slots) {
      const kind = REGISTRY_RECORD_KINDS[slot.kind] ?? slot.kind;
      const visibility = STATE_FACT_VISIBILITIES[slot.visibility] ?? slot.visibility;
      let specific = "实体身份登记";
      if (slot.kind === "ActionSlot") specific = "行动槽 " + slot.actionSlot;
      else if (slot.kind === "AbilitySource") {
        specific = "能力来源 " + (ABILITY_SOURCE_KINDS[slot.sourceKind] ?? slot.sourceKind)
          + (slot.weaponOrdinal != null ? " · 武器序号 " + slot.weaponOrdinal : "")
          + (slot.orderId != null ? " · 订单 #" + slot.orderId : "");
      } else if (slot.kind === "OrderExecution") specific = "订单实例 #" + (slot.orderId ?? "-");

      const card = el("article", "ontology-card");
      const head = el("div", "ontology-card-head");
      head.appendChild(el("strong", "", kind));
      head.appendChild(el("span", "ontology-subject", slot.subject));
      head.appendChild(el("span", "badge " + (slot.visibility === "OwnerPrivate" ? "owner-only" : "success"), visibility));
      card.appendChild(head);
      card.appendChild(el("div", "ontology-value", specific));
      const provenance = el("div", "ontology-provenance");
      for (const [label, detail] of [
        ["归属主体", slot.ownerSubject],
        ["登记来源", slot.sourceId],
        ["登记 tick", slot.tick],
      ]) {
        const item = el("div", "ontology-provenance-item");
        item.appendChild(el("span", "ontology-provenance-label", label));
        item.appendChild(el("span", "ontology-provenance-value", detail ?? "—"));
        provenance.appendChild(item);
      }
      card.appendChild(provenance);
      section.appendChild(card);
    }
    body.appendChild(section);
  }

  if (domainEvents.length) {
    const section = el("section", "ontology-section ontology-event-timeline");
    section.appendChild(el("h4", "ontology-section-title", "领域事件 · 按发生顺序"));
    for (const domainEvent of domainEvents.slice(-60)) {
      const kind = DOMAIN_EVENT_KINDS[domainEvent.kind] ?? domainEvent.kind;
      const extra = [];
      if (domainEvent.moduleId != null) extra.push("模块 #" + domainEvent.moduleId);
      if (domainEvent.kind === "ResourceTransferred") {
        const direction = domainEvent.transferDirection === "Incoming" ? "转入自" : "转出至";
        if (domainEvent.counterpartDomainId != null) extra.push(direction + "域 #" + domainEvent.counterpartDomainId);
        if (domainEvent.amount != null) extra.push("跨域罐数 " + domainEvent.amount);
      } else if (domainEvent.amount != null) extra.push("数量 " + domainEvent.amount);
      if (domainEvent.buffered != null) extra.push("缓冲 " + domainEvent.buffered);
      if (domainEvent.shape) extra.push("形状 " + domainEvent.shape);
      if (domainEvent.liquid != null) extra.push("液性 " + liquidLabel(domainEvent.liquid));
      if (domainEvent.state) extra.push("阶段状态 " + orderStageLabel(domainEvent.state));
      if (domainEvent.stageName != null) extra.push("第 " + ((domainEvent.stageIndex ?? 0) + 1) + " 阶段 " + domainEvent.stageName + (domainEvent.stageOk ? "（通过）" : "（未通过）"));
      if (domainEvent.schedulerTick != null) extra.push("调度步 " + domainEvent.schedulerTick);
      if (domainEvent.deliveredJars != null && domainEvent.totalJars != null) extra.push("交付 " + domainEvent.deliveredJars + "/" + domainEvent.totalJars);
      if (domainEvent.feasible != null) extra.push(domainEvent.feasible ? "可执行" : "不可执行" + (domainEvent.errorCode ? " · " + domainEvent.errorCode : ""));
      if (domainEvent.assemblyVersion != null) extra.push("装配版本 " + domainEvent.assemblyVersion);
      if (domainEvent.detail) extra.push(domainEvent.kind === "ResourceDelivered" ? producerOutputLabel(domainEvent.detail) : domainEvent.detail);

      const card = el("article", "ontology-card ontology-event-card");
      const head = el("div", "ontology-card-head");
      head.appendChild(el("strong", "", kind));
      head.appendChild(el("span", "ontology-subject", "事件 #" + domainEvent.sequence));
      card.appendChild(head);
      if (extra.length) card.appendChild(el("div", "ontology-value", extra.join(" · ")));
      const meta = el("div", "ontology-meta");
      if (domainEvent.tick != null) meta.appendChild(el("span", "", "tick " + domainEvent.tick));
      appendCauseReference(meta, domainEvent.causeSequence);
      card.appendChild(meta);
      section.appendChild(card);
    }
    body.appendChild(section);
  }

  details.appendChild(body);
  root.appendChild(details);
}
const RESOURCE_ZONE_LABELS = ["资源区", "主工作台", "副工作台", "订单区"];
// 形状身份通过符号表达，不为每种元素另建颜色体系。
// 统一使用暖色强调令牌，使资源视觉保持在全站设计语言之内。
const RESOURCE_SHAPE_VISUALS = {
  "木": { symbol: "◆", color: "var(--accent)" },
  "火": { symbol: "▲", color: "var(--accent)" },
  "土": { symbol: "■", color: "var(--accent)" },
  "金": { symbol: "✦", color: "var(--accent)" },
  "水": { symbol: "●", color: "var(--accent)" },
};
const RESOURCE_SHAPE_VISUALS_BY_ID = {
  wood: { symbol: "◆", color: "var(--accent)" },
  fire: { symbol: "▲", color: "var(--accent)" },
  earth: { symbol: "■", color: "var(--accent)" },
  metal: { symbol: "✦", color: "var(--accent)" },
  water: { symbol: "●", color: "var(--accent)" },
};

function resourceZoneLabel(zone) {
  return RESOURCE_ZONE_LABELS[zone] ?? `区 #${zone}`;
}

function resourceShapeMeta(shape) {
  const text = String(shape ?? "");
  return RESOURCE_SHAPE_VISUALS[text]
    ?? RESOURCE_SHAPE_VISUALS_BY_ID[text]
    ?? { symbol: "◇", color: "var(--muted)" };
}

function resourceLiquidClass(liquid) {
  return liquid === 1 ? "liquid-yin" : liquid === 2 ? "liquid-yang" : "liquid-empty";
}

// 渲染拥有者可见的四区资源流转面板：每个 JAR 都是独立身份卡片，
// 展示形状符号/颜色、液性标记、短 JarId 与锁定状态；散装液体则按类型计量。
function appendResourceFlowBoard(root, world) {
  const board = el("div", "resource-flow-board");
  const zones = world.zones ?? [];
  const order = [0, 1, 2, 3];
  const ordered = order.map((id) => zones.find((zone) => zone.zone === id)).filter(Boolean);
  for (const zone of zones) {
    if (!ordered.includes(zone)) ordered.push(zone);
  }

  for (const zone of ordered) {
    const card = el("section", `flow-zone zone-${zone.zone}`);
    const workbench = zone.workbenchId
      ? `<div class="flow-workbench"><span>工作台</span><code title="${htmlEscape(zone.workbenchId)}">${htmlEscape(String(zone.workbenchId).slice(0, 12))}</code></div>`
      : "";
    const jars = zone.jars ?? [];
    const jarHtml = jars.length
      ? jars.map((jar) => {
          const meta = resourceShapeMeta(jar.shape);
          const fullId = String(jar.id ?? "");
          const shortId = fullId.length > 12 ? `${fullId.slice(0, 12)}…` : fullId;
          const liquidClass = resourceLiquidClass(jar.liquid);
          const lock = jar.isLocked
            ? `<em>已锁${jar.lockedExecutionId != null ? ` → 执行 #${jar.lockedExecutionId}` : ""}</em>`
            : "";
          return `<div class="flow-jar ${liquidClass}${jar.isLocked ? " is-locked" : ""}" title="形状 ${htmlEscape(jar.shape)} · 液性 ${htmlEscape(liquidLabel(jar.liquid))} · 完整 JarId：${htmlEscape(fullId)}">
            <b><span class="shape-glyph" style="color:${meta.color}">${htmlEscape(meta.symbol)}</span>${htmlEscape(jar.shape || "未知形状")}</b>
            <span class="liquid-badge ${liquidClass}">${htmlEscape(liquidLabel(jar.liquid))}</span>
            <code>Jar ${htmlEscape(shortId)}</code>
            ${lock}
          </div>`;
        }).join("")
      : `<div class="empty-inline">当前区域没有罐</div>`;

    const stocks = (zone.liquidStocks ?? []).filter((stock) => stock.count > 0 || stock.reservedCount > 0 || stock.availableCount > 0);
    let liquidHtml;
    if (stocks.length) {
      liquidHtml = stocks.map((stock) => `<div class="flow-liquid-row">
        <span>${htmlEscape(liquidLabel(stock.liquid))}</span>
        <b>${stock.count}</b>
        <small>可用 ${stock.availableCount} · 预留 ${stock.reservedCount}</small>
      </div>`).join("");
    } else if (zone.storedLiquidCount > 0) {
      liquidHtml = `<div class="flow-liquid-row">
        <span>${htmlEscape(liquidLabel(zone.storedLiquidType))}</span>
        <b>${zone.storedLiquidCount}</b>
        <small>可用 ${zone.availableLiquidCount} · 预留 ${zone.reservedLiquidCount}</small>
      </div>`;
    } else {
      liquidHtml = `<div class="empty-inline">无散装液库存</div>`;
    }

    const liquidTotal = stocks.length
      ? stocks.reduce((sum, stock) => sum + stock.count, 0)
      : zone.storedLiquidCount;
    const jarCapacity = capacityLabel(zone.jarCapacity);
    const liquidCapacity = capacityLabel(zone.liquidCapacity);
    card.innerHTML = `
      <div class="flow-zone-head">
        <div><span class="zone-kicker">ZONE ${zone.zone + 1} / 4</span><h3>${htmlEscape(resourceZoneLabel(zone.zone))}</h3></div>
        <span class="zone-count">${jars.length} 罐</span>
      </div>
      ${workbench}
      <div class="flow-resource-title">罐实例（形状 · 液性 · JarId）</div>
      <div class="flow-jars">${jarHtml}</div>
      <div class="flow-resource-title">散装液库存</div>
      <div class="flow-liquids">${liquidHtml}</div>
      <div class="flow-capacity">占用 ${jars.length}/${jarCapacity} 罐 · 散装液 ${liquidTotal}/${liquidCapacity}</div>`;
    board.appendChild(card);
  }

  if (!ordered.length) {
    board.appendChild(el("div", "empty-inline", "该域尚未暴露资源世界快照。"));
  }
  root.appendChild(board);
}

function appendResourceWorldDetails(root, own) {
  const world = own?.domain?.world;
  if (!world) return;
  const details = el("details", "detail-disclosure");
  const jarCount = world.zones.reduce((sum, zone) => sum + zone.jars.length, 0);
  const pendingExecutions = world.executions.filter((execution) => execution.state >= 0 && execution.state <= 5).length;
  details.appendChild(
    el("summary", "", `完整资源世界明细（仅自己可见）· ${world.zones.length} 区 · ${jarCount} 罐 · ${world.workbenches.length} 工作台 · ${world.executions.length} 执行（${pendingExecutions} 未终局）`)
  );
  const body = el("div", "detail-body");
  for (const zone of world.zones) {
    body.appendChild(
      el(
        "div",
        "detail-line",
        `区 #${zone.zone} v${zone.version} · 罐 ${zone.jars.length}/${capacityLabel(zone.jarCapacity)} · 液容量 ${capacityLabel(zone.liquidCapacity)} · 存量 ${liquidLabel(zone.storedLiquidType)} ${zone.storedLiquidCount}（预留 ${zone.reservedLiquidCount} / 可用 ${zone.availableLiquidCount}）· 工作台 ${zone.workbenchId ?? "无"} · 槽代 ${zone.slotGeneration} · 可接受液 [${zone.acceptedLiquids.map(liquidLabel).join(",")}]`
      )
    );
    for (const jar of zone.jars) {
      body.appendChild(
        el(
          "div",
          "detail-line small",
          `罐 ${jar.id} · ${jar.shape} / ${liquidLabel(jar.liquid)} · 区 #${jar.zone} · ${jar.isLocked ? `已锁${jar.lockedExecutionId != null ? " → 执行 #" + jar.lockedExecutionId : ""}` : "未锁"}`
        )
      );
    }
    for (const stock of zone.liquidStocks) {
      body.appendChild(el("div", "detail-line small", `散装液分账 ${liquidLabel(stock.liquid)} · 存量 ${stock.count} · 已预留 ${stock.reservedCount} · 可用 ${stock.availableCount}`));
    }
    for (const reservation of zone.reservations) {
      body.appendChild(el("div", "detail-line small", `液体预留 → 执行 #${reservation.executionId} · ${reservation.count}`));
    }
  }
  for (const workbench of world.workbenches) {
    body.appendChild(
      el(
        "div",
        "detail-line",
        `工作台 ${workbench.handle} · ${workbench.id} · 代 ${workbench.generation} · 罐 ${workbench.jarCount}/${capacityLabel(workbench.jarCapacity)} · 液容量 ${capacityLabel(workbench.liquidCapacity)} · 储液 ${liquidLabel(workbench.storedLiquidType)} ${workbench.storedLiquidCount}（预留 ${workbench.reservedLiquidCount} / 可用 ${workbench.availableLiquidCount}）· 队列 ${workbench.queueCount} · 待取结果 ${workbench.pendingResultCount}`
      )
    );
    for (const item of workbench.queue) {
      body.appendChild(el("div", "detail-line small", `队列 → 执行 #${item.executionId} · ${item.operation} · ${item.jarShape}/${liquidLabel(item.jarLiquid)}`));
    }
  }
  for (const execution of world.executions) {
    body.appendChild(
      el(
        "div",
        "detail-line",
        `执行 ${execution.handle}${execution.executionId != null ? " → 订单 #" + execution.executionId : ""} · ${EXECUTION_STATE_LABELS[execution.state] ?? "状态#" + execution.state} · 阶段 ${execution.stageIndex + 1} ${orderStageLabel(execution.stageName)}${execution.stageOk ? "（通过）" : "（未通过）"} · 交付 ${execution.deliveredJars}/${execution.totalJars} · 步数 ${execution.stepCount} · 宏内事件 ${execution.eventCount} · 实际消耗 ${execution.actualCost}`
      )
    );
  }
  details.appendChild(body);
  root.appendChild(details);
}

function describeOrderSkill(skill) {
  if (!skill) return "未绑定技能";
  const effect = skill.effect === "Heal" ? `治疗 ${skill.value}` : `伤害 ${skill.value}`;
  const side = skill.targetSide === "Ally" ? "友方" : "敌方";
  const mode = skill.targetMode === "Group"
    ? `至多 ${skill.maxTargets} 个目标`
    : skill.targetMode === "Random"
      ? `随机 ${skill.maxTargets} 个目标`
      : "单个目标";
  const self = skill.targetSide === "Ally" && skill.allowSelf ? " · 可含自己" : "";
  return `${skill.name}：${effect} · ${side} · ${mode} · 射程 ${skill.range}${self}`;
}

const LOCK_SLOT_LABELS = { Prep: "整备锁", Combat: "交战锁" };

function previewEffectDescription(effect) {
  const unit = effect.unitId != null ? unitName(effect.unitId) : "—";
  const other = effect.otherUnitId != null ? unitName(effect.otherUnitId) : "—";
  switch (effect.kind) {
    case "Damage":
      return `对 ${unit} 造成 ${effect.value} 点伤害`;
    case "Heal":
      return `为 ${unit} 恢复 ${effect.value} 点生命`;
    case "Swap":
      return `交换 ${unit} 与 ${other} 的位置`;
    case "Move":
      return `${unit} 移动到空位（格位 ${effect.value ?? "?"}）`;
    case "SwitchWeapon":
      return `${unit} 切换武器（速度修正 ${effect.value ?? 0}）`;
    case "WeaponConsumed":
      return `${unit} 当前武器耗尽`;
    case "RandomChoice":
      return `随机选择 ${effect.candidateCount ?? "?"} 个候选之一`;
    case "OrderAction":
      return `订单宏：交付 ${effect.value ?? "?"} 件，规划代价 ${effect.candidateCount ?? "?"}`;
    default:
      return String(effect.kind);
  }
}

function showPrepSurface(seed) {
  $("battleRoot").classList.add("hidden");
  $("prepRoot").classList.remove("hidden");
  setNotice("");
  $("apiVersionPill").textContent = `API ${metaInfo?.apiVersion ?? apiVersion ?? "-"}`;
  $("apiVersionPill").title = metaInfo
    ? `内容 ${metaInfo.content?.contentVersion ?? "-"} · ${metaInfo.content?.contentHash ?? ""}`
    : "";
  $("phasePill").textContent = `准备协议 ${state?.preparation?.view?.stage ?? "—"}`;
  $("phasePill").className = "pill accent";
  $("roundPill").textContent = "回合 —";
  $("tickPill").textContent = "Tick —";
  $("revisionPill").textContent = seed == null ? "Rev —" : `种子 ${seed}`;
  const stageSeat = state?.preparation?.view?.actingSeat
    ?? state?.preparation?.view?.initialActingSeat
    ?? handoff?.seat
    ?? "Player0";
  $("viewerPill").textContent = `视角 ${sideLabel(stageSeat)} · 编成`;
  updateMetaDisplay();
}

function seatDisplayName(seat) {
  if (seat === "Player0") return "玩家一（P0）";
  if (seat === "Player1") return "玩家二（P1）";
  return String(seat);
}

function showNoticeForCurrentSurface(message, ok = false) {
  if (state && !state.preparation) {
    setNotice(message, ok);
    return;
  }
  prepNotice = message || "";
  if (state || handoff) render();
  else renderHandoff();
}

function prepRejectText(result) {
  if (result.reject && result.reject !== "None") {
    const label = PREP_REJECT_LABELS[result.reject] ?? String(result.reject);
    return `${label}（${result.reject}）`;
  }
  if (result.ack && !result.ack.accepted) {
    return rejectDescription(result.ack.reject, result.ack.actionReject);
  }
  return "未接受（没有提供原因）";
}

async function submitPreparation(payload) {
  if (busy) return null;
  const previousActingSeat = state?.preparation?.view?.actingSeat ?? null;
  busy = true;
  let result;
  try {
    result = await requestJson(API.preparation, payload);
  } catch (error) {
    prepNotice = "准备请求失败：" + error.message;
    busy = false;
    render();
    return null;
  }
  busy = false;
  const nextView = result.state?.preparation?.view ?? null;
  if (!result.accepted) {
    prepNotice = `准备操作被拒绝：${prepRejectText(result)}`;
    render();
    return result;
  }
  if (payload.operation === "Lock" && previousActingSeat && nextView) {
    const nextActingSeat = nextView.actingSeat ?? null;
    const draftingHandoff = nextActingSeat && nextActingSeat !== previousActingSeat;
    const confirmationSeat = nextView.initialActingSeat ?? null;
    const confirmationHandoff = !nextActingSeat
      && nextView.canStartBattle
      && confirmationSeat
      && confirmationSeat !== previousActingSeat;
    const targetSeat = draftingHandoff ? nextActingSeat : confirmationHandoff ? confirmationSeat : null;
    if (targetSeat) {
      lastSeed = result.state.seed;
      queuePreparationHandoff(
        targetSeat,
        previousActingSeat,
        result.state.seed,
        draftingHandoff ? "draft" : "confirm"
      );
      render();
      return result;
    }
  }

  state = result.state;
  if (payload.operation === "BeginBattle") battleActiveTab = "battle";
  lastSeed = state.seed ?? lastSeed;
  if (payload.operation !== "ConfigureSkillOrders") prepEditing = {};
  formationEditing = {};
  orderTargets = {};
  skillTargets = {};
  prepNotice = "";
  render();
  if (result.ack && !result.ack.accepted) {
    setNotice(`开始战斗被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}`);
  }
  return result;
}

async function resumeForPreparationSeat() {
  if (busy || !handoff) return;
  busy = true;
  try {
    const response = await fetch(API.state);
    if (!response.ok) throw new Error("HTTP " + response.status);
    const next = await response.json();
    const view = next?.preparation?.view;
    const canDraft = view?.actingSeat === handoff.seat;
    const canConfirm = view?.actingSeat == null
      && view?.canStartBattle
      && view?.initialActingSeat === handoff.seat;
    if (!canDraft && !canConfirm) {
      throw new Error(`当前准备协议尚未将控制权交给${seatDisplayName(handoff.seat)}`);
    }
    state = next;
    publicViewMode = false;
    lastSeed = state.seed ?? lastSeed;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    prepActiveTab = canConfirm ? "concepts" : "collection";
    prepCompositionSubTab = "identity";
    skillTargets = {};
    orderTargets = {};
    prepNotice = "";
    busy = false;
    render();
  } catch (error) {
    busy = false;
    prepNotice = "无法接手准备会话：" + error.message;
    render();
  }
}

function renderHandoff() {
  const root = $("prepRoot");
  root.replaceChildren();
  showPrepSurface(handoff?.seed ?? lastSeed);
  if (prepNotice) root.appendChild(el("div", "prep-notice", prepNotice));
  const wrap = el("div", "handoff");
  const card = el("div", "handoff-card");
  if (!handoff) {
    card.appendChild(el("h2", "", "等待开始一局双人热座"));
    card.appendChild(el("p", "", "新对局创建后，由当前准备协议指定首个编成席位；双方按协议顺序完成编成与交接。"));
    wrap.appendChild(card);
    root.appendChild(wrap);
    return;
  }

  const targetName = seatDisplayName(handoff.seat);
  const fromName = handoff.fromSeat ? seatDisplayName(handoff.fromSeat) : "上一席";
  const confirming = handoff.purpose === "confirm";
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

function prepShapeId(value) {
  if (value == null) return "";
  return typeof value === "string" ? value : value.value ?? "";
}

function prepShapeValue(value) {
  const id = prepShapeId(value);
  return id ? { value: id } : null;
}

function prepShapeName(prep, value) {
  const id = prepShapeId(value);
  return (prep.shapes ?? []).find((shape) => shape.id === id)?.name ?? id;
}

function prepLiquidName(value) {
  return value === "Yin" || value === 1 ? "阴液" : value === "Yang" || value === 2 ? "阳液" : value === "Empty" || value === 0 ? "无液" : String(value ?? "");
}

function prepNextKey(prefix, list) {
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

function prepResetLoadout(editor) {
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

function absentBox(label) {
  return el("div", "absent-state", label);
}

function battlefieldSeatPositions(battlefield, seatNumber) {
  const side = seatNumber === 0 ? "Player0" : "Player1";
  return [...(battlefield?.positions ?? [])]
    .filter((position) => position.side === side)
    .sort((a, b) => a.slot - b.slot);
}

function battlefieldDefaultCell(battlefield, seatNumber, slotIndex) {
  const positions = battlefieldSeatPositions(battlefield, seatNumber);
  return positions[slotIndex]?.cell ?? positions[0]?.cell ?? 0;
}

function prepEditorFromSlot(slot, role, seatNumber, prep, battlefield) {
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

function prepUnwrapSelections(items, prefix) {
  return (items ?? []).map((item, index) => {
    const definition = JSON.parse(JSON.stringify(item.definition ?? item));
    return { ...definition, key: item.key ?? prefix + (index + 1), enabled: item.enabled !== false };
  });
}

function ensurePrepEditing(slots, seatNumber, prep, battlefield) {
  for (const slot of slots) {
    if (slot.roleId || Object.prototype.hasOwnProperty.call(prepEditing, slot.slotIndex)) continue;
    prepEditing[slot.slotIndex] = prepEditorFromSlot(slot, null, seatNumber, prep, battlefield);
  }
}

function startEditingSlot(slot, seatNumber) {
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

function prepSelect(labelText, value, options, onChange, wide, className) {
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

function prepNumber(labelText, value, onChange, minimum) {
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

function prepCheck(labelText, checked, onChange, title) {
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

function prepShapeChecks(prep, selectedValues, onChange) {
  const wrap = el("div", "shape-checks");
  const selected = selectedValues.map(prepShapeId);
  for (const shape of prep.shapes ?? []) {
    wrap.appendChild(
      prepCheck(shape.name, selected.includes(shape.id), (checked) => onChange(shape.id, checked))
    );
  }
  return wrap;
}

function prepLibraryAdd(prep, labelText, options, buttonText, onAdd, disabled) {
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

function prepProducerWire(item) {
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

function prepWorkbenchWire(item) {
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

async function savePrepSlot(slot, editor, view) {
  if (busy) return;
  if (!editor.characterInstanceId || !editor.roleId) {
    prepNotice = "保存前请补齐角色；武器槽可以留空（空手）。战场位置请在「战场布阵」中单独安排。";
    render();
    return;
  }
  if (editor.currentWeaponInstanceId && editor.reserveWeaponInstanceId
      && editor.currentWeaponInstanceId === editor.reserveWeaponInstanceId) {
    prepNotice = "当前武器与备用武器必须引用两个不同的武器个体；可以使用相同武器模板的两个独立个体。";
    render();
    return;
  }
  const producers = editor.producers.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: prepProducerWire(item),
  }));
  const workbenches = editor.workbenches.map((item) => ({
    key: item.key,
    enabled: item.enabled !== false,
    definition: prepWorkbenchWire(item),
  }));
  const selection = {
    characterInstanceId: editor.characterInstanceId,
    roleId: editor.roleId,
    cell: 0,
    currentWeaponId: editor.currentWeaponId,
    reserveWeaponId: editor.reserveWeaponId,
    producers,
    workbenches,
    characterSkillInstanceIds: editor.characterSkillInstanceIds ?? [],
    currentWeaponSkillInstanceIds: editor.currentWeaponSkillInstanceIds ?? [],
    reserveWeaponSkillInstanceIds: editor.reserveWeaponSkillInstanceIds ?? [],
    armorInstanceIds: editor.armorInstanceIds ?? [],
  };
  if (editor.currentWeaponInstanceId) selection.currentWeaponInstanceId = editor.currentWeaponInstanceId;
  if (editor.reserveWeaponInstanceId) selection.reserveWeaponInstanceId = editor.reserveWeaponInstanceId;
  await submitPreparation({
    operation: "SetSlot",
    revision: view.revision,
    slotIndex: slot.slotIndex,
    selection,
  });
}

async function configureSkillOrders(skillInstanceId, orders) {
  const view = state.preparation?.view;
  if (!view) return;
  await submitPreparation({
    operation: "ConfigureSkillOrders",
    revision: view.revision,
    skillInstanceId,
    skillOrders: orders,
  });
}

async function createSkillInstance(definitionId) {
  const view = state.preparation?.view;
  if (!view || busy) return;
  busy = true;
  try {
    state = await requestJson(API.createSkillInstance, {
      revision: view.revision,
      definitionId,
    });
    prepEditing = {};
    prepNotice = "已向当前玩家席位的独立技能库存添加卷轴；原有实例及订单配置未改变。";
  } catch (error) {
    prepNotice = "创建技能卷轴失败：" + error.message;
  } finally {
    busy = false;
    render();
  }
}

async function deleteSkillInstance(skillInstanceId) {
  const view = state.preparation?.view;
  if (!view || busy) return;
  if (!window.confirm("从当前玩家席位的技能库存中删除这份卷轴？该实例会从所有角色/武器安装槽位卸下；同定义的其他卷轴不受影响。")) return;
  busy = true;
  try {
    state = await requestJson(API.deleteSkillInstance, {
      revision: view.revision,
      skillInstanceId,
    });
    prepEditing = {};
    prepNotice = "已从玩家席位库存删除该技能实例，并从所有安装槽位卸下；其他同定义实例及其订单保持不变。";
  } catch (error) {
    prepNotice = "删除技能卷轴失败：" + error.message;
  } finally {
    busy = false;
    render();
  }
}

async function transferSkillInstance(sourceCharacterInstanceId, targetCharacterInstanceId, skillInstanceId) {
  const view = state.preparation?.view;
  if (!view || busy || !targetCharacterInstanceId) return;
  busy = true;
  try {
    state = await requestJson(API.transferSkillInstance, {
      revision: view.revision,
      sourceCharacterInstanceId,
      targetCharacterInstanceId,
      skillInstanceId,
    });
    prepEditing = {};
    prepNotice = "卷轴已转移；实例 ID 与订单配置保持不变，持有关系已更新。";
  } catch (error) {
    prepNotice = "转移技能卷轴失败：" + error.message;
  } finally {
    busy = false;
    render();
  }
}

function prepNewOrderId(existingOrders) {
  const existing = new Set((existingOrders ?? []).map(order => order.id).filter(Boolean));
  let candidate;
  do {
    candidate = `order-${crypto.randomUUID()}`;
  } while (existing.has(candidate));
  return candidate;
}

function prepSkillOrdersWire(skill) {
  return (skill.orders ?? []).map((order) => ({
    id: order.id,
    enabled: order.enabled !== false,
    requirements: (order.requirements ?? []).map((req) => ({
      shape: prepShapeValue(prepShapeId(req.shape)),
      liquid: req.liquid,
      count: Number(req.count),
    })),
  }));
}

function prepOrderLevelSummary(order) {
  if (!order.resolvedLevel) return "未达 Lv.1 门槛：交付后不触发技能";
  const effect = order.resolvedTier;
  if (!effect) return `触发 Lv.${order.resolvedLevel}`;
  return `触发 Lv.${order.resolvedLevel} · ${effect.effect === "Heal" ? "治疗" : "伤害"} ${effect.value} · 射程 ${effect.range} · ${effect.targetMode}/${effect.maxTargets}`;
}

function prepSeatSkillInventory(prep) {
  // 库存归当前玩家席位所有；装配宿主不负责划分库存所有权。
  return prep.view?.skillInventory?.instances ?? [];
}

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
          const next = [...(editor[group.property] ?? [])];
          if (value === "") next.splice(slotIndex, 1);
          else next[slotIndex] = value;
          editor[group.property] = next.filter(Boolean);
          render();
        }));
      }
    }
    section.appendChild(card);
  }

  const orderHead = el("div", "loadout-head");
  orderHead.appendChild(el("b", "", "技能实例的订单槽（手动配置需求）"));
  section.appendChild(orderHead);
  section.appendChild(el("div", "loadout-sub", "订单属于技能实例本身：每份订单实例可以启用/停用，需求由你逐条配置形状、液性与数量。订单交付成功后才触发技能；总 Jar 数只决定触发等级，不消耗技能实例。"));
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
      `Lv.${tier.level} ≥ ${tier.minimumTotalJars} Jar · ${tier.effect === "Heal" ? "治疗" : "伤害"} ${tier.value} · 射程 ${tier.range} · ${tier.targetMode}/${tier.maxTargets} · ${tier.targetSide}${tier.allowSelf ? "（可对自己）" : ""}`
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
        reqRow.appendChild(prepSelect("形状", shapeValue, (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), async (value) => {
          const wire = prepSkillOrdersWire(skill);
          const target = wire.find((item) => item.id === order.id);
          target.requirements[reqIndex].shape = prepShapeValue(value);
          await configureSkillOrders(skill.instanceId, wire);
        }));
        reqRow.appendChild(prepSelect("液性", req.liquid, [{ value: "Yin", label: "阴液" }, { value: "Yang", label: "阳液" }, { value: "Empty", label: "空罐" }], async (value) => {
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
          if ((order.requirements ?? []).length <= 1) { prepNotice = "每份订单至少保留一条资源需求。"; render(); return; }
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
        const used = new Set(target.requirements.map((item) => prepShapeId(item.shape) + "|" + item.liquid));
        let nextRequirement = null;
        for (const liquid of ["Yin", "Yang", "Empty"]) {
          const shape = (prep.shapes ?? []).find((item) => !used.has(item.id + "|" + liquid));
          if (shape) { nextRequirement = { shape, liquid }; break; }
        }
        if (!nextRequirement) { prepNotice = "所有形状与液性的组合都已配置，请修改现有需求。"; render(); return; }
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
      prepNotice = "";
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
          prepNotice = "额外形状不能与主形状重复，请先把该形状从主形状移除。"; render(); return;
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
        if (editor.workbenches.length >= 2) { prepNotice = "每单位至多一主一副两个工作台。"; render(); return; }
        const item = JSON.parse(JSON.stringify(source));
        const used = editor.workbenches.map((entry) => entry.slot);
        item.slot = !used.includes("Main") ? "Main" : (item.slot === "Secondary" ? "Secondary" : (!used.includes("Secondary") ? "Secondary" : item.slot));
        item.acceptedLiquids = [...(item.acceptedLiquids ?? [])];
        item.storedLiquidType = item.storedLiquidType ?? "Yin";
        item.enabled = true;
        item.key = prepNextKey("w", editor.workbenches);
        editor.workbenches.push(item);
        prepNotice = "";
        render();
      }, false
    ));
  }
  if (editor.workbenches.length === 0) bench.appendChild(absentBox("空工作台组成：无罐成形／处理能力，合法态。"));
  wrap.appendChild(bench);

  return wrap;
}

function prepLoadoutSummary(prep, slot) {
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

function buildDraftSlot(slot, seatNumber, prep, view, activeTab = "identity") {
  const editor = prepEditing[slot.slotIndex];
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
          `Lv.${tier.level} ≥${tier.minimumTotalJars} JAR · ${tier.effect} ${tier.value} · ${tier.targetSide} · ${tier.maxTargets}目标 · 射程${tier.range}`).join("；");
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
      prepNotice = "";
      render();
      return;
    }

    const nextRole = (prep.roles ?? []).find((item) => item.id === character.roleId);
    if (!nextRole) {
      prepNotice = "收藏中的角色模板已不存在，不能加入本场队伍。";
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
    prepNotice = "";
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
      prepNotice = "";
      render();
    }, "secondary small"));
  }
  if (slot.roleId) {
    controls.appendChild(button("取消修改", () => { delete prepEditing[slot.slotIndex]; prepNotice = ""; render(); }, "secondary small"));
  }
  card.appendChild(controls);
  return card;
}

function buildFormationSlot(slot, seatNumber, prep, view) {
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

function prepWeaponDefinition(prep, id) {
  return (prep.weapons ?? []).find((weapon) => weapon.id === id) ?? null;
}

function prepCategoryText(prep, id) {
  const category = (prep.weaponCategories ?? []).find((item) => item.id === id);
  return category ? `${category.name}（${category.id}）` : String(id ?? "—");
}

function prepExclusiveSkillRoles(prep, definitionId) {
  const skill = (prep.skills ?? []).find((item) => item.id === definitionId);
  return Array.isArray(skill?.exclusiveRoleIds) ? skill.exclusiveRoleIds : [];
}

function prepExclusiveRoleNames(prep, roleIds) {
  return (roleIds ?? []).map((id) => {
    const role = (prep.roles ?? []).find((item) => item.id === id);
    return role ? `${role.name}（${id}）` : id;
  });
}

function prepExclusiveSkillsForRole(prep, role) {
  return (prep.skills ?? []).filter((skill) =>
    Array.isArray(skill.exclusiveRoleIds) && skill.exclusiveRoleIds.includes(role?.id));
}

function prepRequirementText(prep, requirement) {
  const liquid = typeof requirement.liquid === "number"
    ? (requirement.liquid === 1 ? "Yin" : requirement.liquid === 2 ? "Yang" : "Empty")
    : requirement.liquid;
  const shape = prepShapeId(requirement.shape);
  return `${prepShapeName(prep, shape)}×${requirement.count}（${prepLiquidName(liquid)}）`;
}

function prepChannelName(channel) {
  const map = {
    Strike: "打击", Slash: "斩击", Wood: "木", Fire: "火", Earth: "土", Metal: "金", Water: "水",
  };
  return map[channel] ?? channel;
}

function prepSkillLevelsText(definition) {
  const tiers = [...(definition?.powerTiers ?? [])].sort((a, b) => a.level - b.level);
  if (!tiers.length) return "未定义技能等级效果";
  return tiers.map((tier) => {
    const effect = tier.effect === "Heal" ? "治疗" : "伤害";
    const side = tier.targetSide === "Ally" ? "己方" : "敌方";
    const effects = (tier.effects ?? []).map((item) => `${item.channel ? prepChannelName(item.channel) : (item.amount < 0 ? "治疗" : "真实伤害")} ${item.amount > 0 ? "+" : ""}${item.amount}`).join(" + ");
    return `Lv.${tier.level}（需求合计 ≥ ${tier.minimumTotalJars} Jar）：${effect} ${tier.value}${effects ? ` [${effects}]` : ""} · 射程 ${tier.range} · 目标 ${tier.targetMode}/${tier.maxTargets} · ${side}${tier.allowSelf ? " · 可对自己" : ""}`;
  }).join("；");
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
    if (busy || deployed) return;
    const numericValues = [maxHp, baseTick, physicalAttack, magicAttack, skillSlotCapacity].map(input => Number(input.value));
    if (numericValues.some(value => !Number.isInteger(value) || !Number.isFinite(value))) {
      prepNotice = "角色属性必须填写整数。";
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
      prepNotice = "资源区容量必须是大于或等于 0 的整数。";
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
        prepNotice = "五种 JAR 的初始库存必须填写非负整数，且总数不能超过资源区初始容量。";
        render();
        return;
      }
    }
    try {
      busy = true;
      state = await requestJson(API.updateCharacterProfile, {
        revision: prep.view.revision,
        characterInstanceId: character.characterInstanceId,
        profile: nextProfile,
      });
      prepNotice = "角色个体属性已保存；共享原型未被修改。";
    } catch (error) {
      prepNotice = "保存角色个体属性失败：" + error.message;
    } finally {
      busy = false;
      render();
    }
  }, "order");
  save.disabled = busy || deployed || isPublicView();
  editor.appendChild(save);
  editor.appendChild(el("div", "loadout-sub", deployed
    ? "角色正在本场阵容中，先清除部署关系再修改本体属性。"
    : "行动读条的最终有效值还会叠加当前武器的 TickModifier；这里仅编辑角色本体 BaseTick。"));
  return editor;
}

function buildCharacterCollectionPanel(prep) {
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
  createCard.appendChild(button("创建并加入我的角色队伍", async () => {
    if (busy || !roleSelect.value) return;
    try {
      busy = true;
      state = await requestJson(API.createCharacter, { roleId: roleSelect.value, name: nameInput.value.trim() || null });
      prepNotice = "新的角色个体已保存到当前玩家的持久角色库。";
    } catch (error) {
      prepNotice = "创建角色个体失败：" + error.message;
    } finally {
      busy = false;
      render();
    }
  }, "order"));
  panel.appendChild(createCard);

  const collection = state.characterCollection;
  const characters = collection?.characters ?? [];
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
      if (busy || deployed || targetLocked) return;
      try {
        busy = true;
        const result = await requestJson(API.transferCharacter, {
          revision: prep.view.revision,
          characterInstanceId: character.characterInstanceId,
        });
        state = result.state;
        prepNotice = result.accepted
          ? `已将个体 ${character.characterInstanceId} 移交至${sideName(targetSeat)}；角色身份保持不变，席位库存中的武器与技能实例留在原玩家。`
          : `个体移交未接受：${result.reject ?? "未知原因"}`;
      } catch (error) {
        prepNotice = "个体移交失败：" + error.message;
      } finally {
        busy = false;
        render();
      }
    }, "secondary small");
    transfer.disabled = busy || deployed || !!targetLocked;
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
    if (busy || !weaponDefinitionSelect.value) return;
    try {
      busy = true;
      state = await requestJson(API.createWeaponInstance, {
        revision: prep.view.revision,
        definitionId: weaponDefinitionSelect.value,
      });
      prepNotice = "已从模板创建独立武器个体，实例 ID 已写入当前玩家库存。";
    } catch (error) {
      prepNotice = "创建武器个体失败：" + error.message;
    } finally {
      busy = false;
      render();
    }
  }, "order small");
  createWeaponButton.disabled = busy;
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
        if (busy) return;
        try {
          busy = true;
          state = await requestJson(API.updateWeaponProfile, {
            revision: prep.view.revision,
            weaponInstanceId: weapon.instanceId,
            profile,
          });
          prepNotice = `武器个体 ${weapon.instanceId} 的独立属性已保存；共享模板未被修改。`;
        } catch (error) {
          prepNotice = "保存武器个体属性失败：" + error.message;
        } finally {
          busy = false;
          render();
        }
      }, "small");
      saveProfile.disabled = busy;
      editor.appendChild(saveProfile);
      item.appendChild(editor);
    }

    const installed = characters.some(character =>
      character.loadout?.currentWeaponInstanceId === weapon.instanceId ||
      character.loadout?.reserveWeaponInstanceId === weapon.instanceId);
    const removeWeapon = button("删除", async () => {
      if (busy || installed) return;
      try {
        busy = true;
        state = await requestJson(API.deleteWeaponInstance, {
          revision: prep.view.revision,
          weaponInstanceId: weapon.instanceId,
        });
        prepNotice = "武器个体已从当前玩家库存删除。";
      } catch (error) {
        prepNotice = "删除武器个体失败：" + error.message;
      } finally {
        busy = false;
        render();
      }
    }, "ghost small");
    removeWeapon.disabled = busy || installed;
    item.appendChild(removeWeapon);
    if (installed) item.appendChild(el("div", "loadout-sub", "当前仍被角色组合引用；先卸下武器再删除。"));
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
    if (busy || !armorDefinitionSelect.value) return;
    try {
      busy = true;
      state = await requestJson(API.createArmorInstance, {
        revision: prep.view.revision,
        definitionId: armorDefinitionSelect.value,
      });
      prepNotice = "已创建独立防具个体；后续编辑只修改该实例的 Profile。";
    } catch (error) {
      prepNotice = "创建防具个体失败：" + error.message;
    } finally {
      busy = false;
      render();
    }
  }, "order small");
  createArmorButton.disabled = busy;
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
      if (busy) return;
      try {
        busy = true;
        state = await requestJson(API.updateArmorProfile, {
          revision: prep.view.revision,
          armorInstanceId: armor.instanceId,
          profile,
        });
        prepNotice = `防具个体 ${armor.instanceId} 的独立防御与抗性已保存；共享模板未被修改。`;
      } catch (error) {
        prepNotice = "保存防具个体属性失败：" + error.message;
      } finally {
        busy = false;
        render();
      }
    }, "small");
    saveArmorProfile.disabled = busy;
    editor.appendChild(saveArmorProfile);
    item.appendChild(editor);

    const installed = characters.some(character =>
      (character.loadout?.armorInstanceIds ?? []).includes(armor.instanceId));
    const removeArmor = button("删除", async () => {
      if (busy || installed) return;
      try {
        busy = true;
        state = await requestJson(API.deleteArmorInstance, {
          revision: prep.view.revision,
          armorInstanceId: armor.instanceId,
        });
        prepNotice = "防具个体已从当前玩家库存删除。";
      } catch (error) {
        prepNotice = "删除防具个体失败：" + error.message;
      } finally {
        busy = false;
        render();
      }
    }, "ghost small");
    removeArmor.disabled = busy || installed;
    item.appendChild(removeArmor);
    if (installed) item.appendChild(el("div", "loadout-sub", "该防具个体仍被角色组成引用；先从角色组成卸下再删除。"));
    armorBox.appendChild(item);
  }
  panel.appendChild(armorBox);
  return panel;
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

function renderPreparation() {
  const publicViewButton = $("togglePublicViewBtn");
  if (publicViewButton) publicViewButton.hidden = true;
  const root = $("prepRoot");
  root.replaceChildren();
  showPrepSurface(state.seed);
  const prep = state.preparation;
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
  if (prepNotice) root.appendChild(el("div", "prep-notice", prepNotice));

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
      if (savedSlots.length <= 1) { prepNotice = "每方至少上场 1 人。"; render(); return; }
      const last = [...savedSlots].sort((a, b) => a.slotIndex - b.slotIndex).at(-1);
      delete prepEditing[last.slotIndex];
      submitPreparation({ operation: "ClearSlot", revision: view.revision, slotIndex: last.slotIndex });
    }, "secondary small");
    minus.disabled = count <= 1 || busy;
    const plus = button("＋ 增加一人", () => {
      if (count >= maxUnits) { prepNotice = "已达到本局容量上限。"; render(); return; }
      const target = slots.find((slot) => !slot.roleId && prepEditing[slot.slotIndex]);
      prepNotice = target ? `请填写槽位 ${target.slotIndex + 1}：选择角色并保存即可增加一人。` : "请填写下一个空槽位后保存。";
      render();
      if (target) $("prepRoot").querySelector(`.roster-slot:nth-child(${target.slotIndex + 1})`)?.scrollIntoView({ behavior: "smooth", block: "start" });
    }, "secondary small");
    plus.disabled = count >= maxUnits || busy;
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
      const control = button(tab.label, () => { prepActiveTab = tab.id; render(); },
        "prep-workbench-tab" + (prepActiveTab === tab.id ? " active" : ""));
      control.setAttribute("aria-current", prepActiveTab === tab.id ? "page" : "false");
      nav.appendChild(control);
    }
    root.appendChild(nav);
    const activeDescription = tabs.find((tab) => tab.id === prepActiveTab) ?? tabs[0];
    root.appendChild(el("div", "prep-workbench-description", activeDescription.note));
    if (prepActiveTab === "collection") {
      root.appendChild(buildCharacterCollectionPanel(prep));
    } else if (prepActiveTab === "concepts") {
      root.appendChild(renderConceptPanel(view, preparing));
    } else if (prepActiveTab === "prototypes") {
      root.appendChild(renderPrototypeCatalog(prep));
    } else if (prepActiveTab === "deployment") {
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
        const control = button(tab.label, () => { prepCompositionSubTab = tab.id; render(); },
          "prep-workbench-tab" + (prepCompositionSubTab === tab.id ? " active" : ""));
        control.setAttribute("aria-current", prepCompositionSubTab === tab.id ? "page" : "false");
        subNav.appendChild(control);
      }
      root.appendChild(subNav);
      const grid = el("div", "prep-grid");
      for (const slot of slots) {
        grid.appendChild(buildDraftSlot(slot, seatNumber, prep, view, prepCompositionSubTab));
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


const EVENT_TONES = {
  ActionStepExecuted: "action",
  ActionSkipped: "skip",
  DamageDealt: "damage",
  Healed: "heal",
  UnitDied: "death",
  WeaponSwitched: "weapon",
  WeaponConsumed: "weapon",
  OrderActionResolved: "order",
  OrderStageReached: "order-stage",
  AssemblyChanged: "private",
  TickAdvanced: "tick",
  GameEnded: "end",
};

function focusEventRow(sequence) {
  let row = document.getElementById("event-" + sequence);
  if (!row && (state?.events ?? []).some(event => event.sequence === sequence)) {
    // 因果链接优先于当前搜索/筛选条件：先显示其来源事件。
    eventTimeline.query = "";
    eventTimeline.category = "all";
    const search = $("eventSearch");
    const category = $("eventCategoryFilter");
    if (search) search.value = "";
    if (category) category.value = "all";
    renderEvents();
    row = document.getElementById("event-" + sequence);
  }
  if (!row) {
    setNotice(`起因事件 #${sequence} 不在当前视角可见的事件窗口内。`);
    return;
  }
  // 因果导航必须先展开事件时间线工作区；如果面板仍处于
  // display:none 状态，浏览器会忽略其中的焦点定位请求。
  if (battleActiveTab !== "events") {
    battleActiveTab = "events";
    renderBattleWorkspace();
  }
  const reduceMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches ?? false;
  row.scrollIntoView({ behavior: reduceMotion ? "auto" : "smooth", block: "center" });
  row.focus({ preventScroll: true });
  row.classList.remove("flash");
  void row.offsetWidth;
  row.classList.add("flash");
  setTimeout(() => row.classList.remove("flash"), 1600);
}

function renderBattleWorkspace() {
  const nav = $("battleWorkspaceNav");
  const main = $("battleMainCol");
  const side = $("battleSideCol");
  if (!nav || !main || !side) return;
  const layouts = {
    battle: { main: ["battlePanel", "resultPanel", "sessionPanel"], side: ["telemetryPanel", "timelinePanel"] },
    domain: { main: ["domainPanel"], side: [] },
    telemetry: { main: [], side: ["telemetryPanel"] },
    events: { main: [], side: ["timelinePanel"] },
    replay: { main: ["sessionPanel"], side: [] },
  };
  const layout = layouts[battleActiveTab] ?? layouts.battle;
  const visible = new Set([...layout.main, ...layout.side]);
  for (const id of ["battlePanel", "domainPanel", "resultPanel", "sessionPanel", "telemetryPanel", "timelinePanel"]) {
    const panel = $(id);
    if (panel) panel.classList.toggle("workspace-panel-hidden", !visible.has(id));
  }
  main.classList.toggle("workspace-column-hidden", layout.main.length === 0);
  side.classList.toggle("workspace-column-hidden", layout.side.length === 0);
  $("battleRoot").classList.toggle("workspace-single-column", layout.main.length === 0 || layout.side.length === 0);
  for (const control of nav.querySelectorAll("[data-battle-tab]")) {
    const active = control.dataset.battleTab === battleActiveTab;
    control.classList.toggle("active", active);
    control.setAttribute("aria-current", active ? "page" : "false");
  }
}

function appendReplayView(root, view, title) {
  const section = el("section", "replay-section");
  section.appendChild(el("h3", "", title));
  const battle = view.battle;
  section.appendChild(
    el(
      "div",
      "replay-summary",
      `状态 ${STATUS_LABELS[view.status] ?? view.status} · 回合 ${battle.round} · tick ${battle.worldTick} · 阶段 ${battle.phase} · 结果 ${battle.outcome ?? "-"}`
    )
  );
  const units = el("div", "replay-units");
  for (const unit of battle.units) {
    const side = sideName(unit.side);
    const weapon = unit.currentWeaponId ?? "无";
    const revealed = unit.revealedWeaponIds?.length ? ` · 已揭示 [${unit.revealedWeaponIds.join(", ")}]` : "";
    units.appendChild(
      el("div", "detail-line", `${side} · 单位 #${unit.unitId} · 角色 ${unit.roleName ?? unit.roleId ?? "-"} · 格 ${unit.cell} · HP ${unit.hp}/${unit.maxHp} · 进度 ${unit.progress}/${unit.tickTarget ?? "?"} · 武器 ${weapon}${unit.hasHiddenReserve ? " · 备用未揭示" : ""}${revealed}${unit.dead ? " · 已倒下" : ""}`)
    );
  }
  section.appendChild(units);
  for (const own of view.ownUnits ?? []) {
    const domainView = el("div", "domain replay-domain");
    appendDomain(domainView, view, own);
    section.appendChild(domainView);
  }
  root.appendChild(section);
}

function appendReplayContext(root, context) {
  if (!context) return;
  const section = el("section", "replay-section replay-context");
  section.appendChild(el("h3", "", "配置摘要与概念签名"));
  const digestDetails = el("details", "detail-disclosure");
  digestDetails.appendChild(el("summary", "", "查看 KernelCanonical 配置摘要 v6"));
  digestDetails.appendChild(el("code", "", context.configurationDigest ?? "—"));
  section.appendChild(digestDetails);
  const concepts = context.concepts ?? {};
  const ids = concepts.ids ?? {};
  const signatures = concepts.signatures ?? {};
  for (const slot of CONCEPT_SLOTS) {
    const row = el("div", "replay-context-row");
    const descriptor = (context.conceptCatalog ?? []).find(item => item.slot === slot.id && item.id === ids[slot.id]);
    row.appendChild(el("strong", "", `${slot.label} · ${descriptor?.name ?? ids[slot.id] ?? "—"}（${ids[slot.id] ?? "—"}）`));
    const diagnostics = el("details", "detail-disclosure");
    diagnostics.appendChild(el("summary", "", "查看签名与能力"));
    diagnostics.appendChild(el("code", "", signatures[slot.id] ?? "—"));
    for (const capability of descriptor?.capabilities ?? []) diagnostics.appendChild(el("div", "loadout-sub", capability));
    row.appendChild(diagnostics);
    section.appendChild(row);
  }
  const phaseDetails = el("details", "detail-disclosure");
  phaseDetails.appendChild(el("summary", "", `阶段图 ${context.phaseGraphId} · ${context.phaseNodes?.length ?? 0} 个节点 · ${context.phaseTransitions?.length ?? 0} 条迁移`));
  const phaseBody = el("div", "detail-body");
  phaseBody.appendChild(el("div", "detail-line", `实际阶段轨迹：${(context.phaseTrace ?? []).join(" → ") || "—"}`));
  for (const node of context.phaseNodes ?? []) phaseBody.appendChild(el("div", "detail-line", `${node.name ?? node.id} · ${node.id} · 能力 ${(node.capabilities ?? []).join("、") || "无"}`));
  for (const edge of context.phaseTransitions ?? []) phaseBody.appendChild(el("div", "detail-line", `${edge.fromPhaseId} —${edge.trigger}→ ${edge.toPhaseId}`));
  phaseDetails.appendChild(phaseBody);
  section.appendChild(phaseDetails);
  const protocolDetails = el("details", "detail-disclosure");
  protocolDetails.appendChild(el("summary", "", `准备协议 ${context.preparationProtocolId} · ${context.preparationNodes?.length ?? 0} 个节点 · ${context.preparationTransitions?.length ?? 0} 条迁移`));
  const protocolBody = el("div", "detail-body");
  protocolBody.appendChild(el("div", "detail-line", `实际准备轨迹：${(context.preparationTrace ?? []).join(" → ") || "—"}`));
  for (const node of context.preparationNodes ?? []) protocolBody.appendChild(el("div", "detail-line", `${node.id} · 能力 ${(node.capabilities ?? []).join("、") || "无"}`));
  for (const edge of context.preparationTransitions ?? []) protocolBody.appendChild(el("div", "detail-line", `${edge.from} —${edge.trigger}→ ${edge.to}`));
  protocolDetails.appendChild(protocolBody);
  section.appendChild(protocolDetails);
  root.appendChild(section);
}

function renderReplayDialog() {
  const body = $("replayBody");
  const meta = $("replayMeta");
  body.replaceChildren();
  if (!replayDocument) return;
  const replay = replayDocument.replay;
  meta.textContent = `只读 · 格式 ${replayDocument.format} · API ${replayDocument.apiVersion} · 内容 ${replayDocument.contentVersion} · 视角 ${replay.viewer}`;
  const warning = el("div", "replay-warning", "以下是导出瞬间的静态快照，不会随实时对局更新；包含初始配置与导出时的当前投影，不提供导入、恢复或继续行动。");
  body.appendChild(warning);
  appendReplayContext(body, replayDocument.context);
  appendReplayView(body, replay.initialView, "初始配置（开战前；含己方私有资源世界）");
  const finalWrap = el("section", "replay-section");
  finalWrap.appendChild(el("h3", "", "导出时的当前投影"));
  const finalView = replay.finalView;
  finalWrap.appendChild(
    el(
      "div",
      "replay-summary",
      `状态 ${STATUS_LABELS[finalView.status] ?? finalView.status} · 回合 ${finalView.battle.round} · tick ${finalView.battle.worldTick} · 阶段 ${finalView.battle.phase} · 结果 ${finalView.battle.outcome ?? "-"}`
    )
  );
  for (const own of finalView.ownUnits ?? []) {
    const domainView = el("div", "domain replay-domain");
    appendDomain(domainView, finalView, own);
    finalWrap.appendChild(domainView);
  }
  body.appendChild(finalWrap);
  const eventSection = el("section", "replay-section");
  eventSection.appendChild(el("h3", "", `完整可见事件（${replay.events.length}）`));
  for (const event of replay.events) {
    const row = el("div", "event");
    row.appendChild(el("span", "seq", `#${event.sequence}`));
    row.appendChild(el("span", "kind", EVENT_LABELS[event.kind] ?? event.kind));
    row.appendChild(el("span", "detail", formatEvent(event)));
    eventSection.appendChild(row);
  }
  body.appendChild(eventSection);
}

async function openReplayDialog() {
  if (!state?.view || state.preparation) {
    setNotice("完成双方编成并进入战斗后，才能查看只读回放。");
    return;
  }
  try {
    replayDocument = await fetchReadOnlyReplay();
    renderReplayDialog();
    const dialog = $("replayDialog");
    if (!dialog.open) dialog.showModal();
  } catch (error) {
    setNotice("读取只读回放失败：" + error.message);
  }
}

async function newGame() {
  if (busy) return;
  const raw = $("seedInput").value.trim();
  let seed = null;
  if (raw !== "") {
    const parsed = Number(raw);
    if (!Number.isSafeInteger(parsed) || parsed < 0) {
      showNoticeForCurrentSurface("种子必须是非负整数。");
      return;
    }
    seed = parsed;
  }
  busy = true;
  try {
    state = await requestJson(API.newGame, { seed });
    lastSeed = state.seed ?? null;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    orderTargets = {};
    skillTargets = {};
    replayDocument = null;
    if ($("replayDialog").open) $("replayDialog").close();
    prepNotice = "";
    setNotice("");
    render();
  } catch (error) {
    showNoticeForCurrentSurface("新对局失败：" + error.message);
  } finally {
    busy = false;
    updateBattleControls();
  }
}

/* =====================================================================
 * 战斗投影、命令交互、热座交接与回放。
 * 准备阶段编辑逻辑集中在上方工作台区域；
 * 本区域负责呈现当前对局及按观察者范围裁剪的投影。
 * ===================================================================== */

let battleUi = {
  turnKey: null,
  pendingId: null,
  composer: { order: "PrepFirst", prep: null, combat: null },
  history: [],
  baseContext: { candidates: [], view: null },
  afterFirstContext: null,
  error: null,
  syncing: false,
  syncingToken: 0,
  submitting: false,
  ticking: false,
  autoTick: true,
  tickSpeed: 520,
  timer: null,
  battlefield: null,
};

const contentCatalog = {
  weapons: new Map(),
  skills: new Map(),
  roles: new Map(),
};

function htmlEscape(value) {
  return String(value ?? "").replace(/[&<>"']/g, (ch) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
  }[ch]));
}

function rememberCatalog(prep) {
  if (!prep) return;
  for (const weapon of prep.weapons ?? []) contentCatalog.weapons.set(weapon.id, weapon);
  for (const skill of prep.skills ?? []) contentCatalog.skills.set(skill.id, skill);
  for (const role of prep.roles ?? []) contentCatalog.roles.set(role.id, role);
  if (prep.view?.battlefield) battleUi.battlefield = prep.view.battlefield;
}

function rememberMetaCatalog(catalog) {
  if (!catalog) return;
  for (const weapon of catalog.weapons ?? []) contentCatalog.weapons.set(weapon.id, weapon);
  for (const skill of catalog.skills ?? []) contentCatalog.skills.set(skill.id, skill);
  for (const role of catalog.roles ?? []) contentCatalog.roles.set(role.id, role);
}

function weaponName(id) {
  if (!id) return "徒手";
  return contentCatalog.weapons.get(id)?.name ?? id;
}

function roleDisplayName(roleId, roleName) {
  return roleName ?? contentCatalog.roles.get(roleId)?.name ?? roleId ?? "单位";
}

function sideLabel(side) {
  return side === "Player0" ? "玩家一" : side === "Player1" ? "玩家二" : String(side ?? "");
}

function unitLabelFor(unitId, view = state?.view) {
  if (unitId == null) return "—";
  const unit = (view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  if (!unit) return `单位 #${unitId}`;
  return `${roleDisplayName(unit.roleId, unit.roleName)}（#${unitId}）`;
}

function isAwaitingHandoff() {
  return Boolean(
    !publicViewMode
    && state?.hotSeat
    && state.view?.status === "Active"
    && state.pendingSeat
    && state.pendingSeat !== state.activeSeat
  );
}

function cancelAutoTick() {
  if (battleUi.timer != null) {
    clearTimeout(battleUi.timer);
    battleUi.timer = null;
  }
}

function resetComposerState() {
  battleUi.composer = { order: "PrepFirst", prep: null, combat: null };
  battleUi.history = [];
  battleUi.afterFirstContext = null;
  battleUi.error = null;
  battleUi.draftId = null;
  battleUi.syncing = false;
  battleUi.syncingToken++;
}

function resetBattleRuntime() {
  cancelAutoTick();
  battleUi.turnKey = null;
  battleUi.pendingId = null;
  battleUi.baseContext = { candidates: [], view: null };
  battleUi.submitting = false;
  battleUi.ticking = false;
  battleUi.autoTick = true;
  resetComposerState();
}

function syncBattleTurnFromState() {
  if (isPublicView()) {
    cancelAutoTick();
    battleUi.turnKey = null;
    battleUi.pendingId = null;
    resetComposerState();
    battleUi.baseContext = { candidates: [], view: state?.view ?? null };
    return;
  }
  const view = state?.view;
  const active = view?.status === "Active";
  const pendingId = view?.battle?.pendingUnitId ?? null;
  const key = `${state?.activeSeat ?? ""}:${view?.viewer ?? ""}:${pendingId ?? ""}`;
  if (!active) {
    if (battleUi.turnKey !== key) {
      battleUi.turnKey = key;
      resetComposerState();
      battleUi.baseContext = { candidates: [], view: null };
    }
    battleUi.pendingId = null;
    return;
  }
  if (battleUi.turnKey === key) {
    if (pendingId == null) battleUi.pendingId = null;
    return;
  }
  battleUi.turnKey = key;
  resetComposerState();
  battleUi.pendingId = pendingId;
  const handoff = isAwaitingHandoff();
  battleUi.baseContext = handoff
    ? { candidates: [], view }
    : { candidates: state.availableActions ?? [], view };
}

function composerPrepStep(prep) {
  if (!prep) return null;
  if (prep.kind === "Switch") return { actionId: "prep.switch" };
  if (prep.kind === "Swap") return { actionId: "prep.swap", targetUnitId: prep.targetUnitId ?? null, targetPositionId: prep.targetPositionId };
  return null;
}

function composerCombatStep(combat) {
  if (!combat) return null;
  if (combat.kind === "Attack") {
    return { actionId: "combat.attack", targetUnitId: combat.targetUnitId ?? null };
  }
  if (combat.kind === "Skill") {
    return {
      actionId: "combat.use_skill",
      targetUnitId: combat.targetUnitId ?? null,
      skillInstanceId: combat.skillInstanceId,
      skillOrderInstanceId: combat.skillOrderInstanceId,
      optionId: combat.optionId,
      optionVersion: combat.optionVersion,
    };
  }
  return null;
}

function buildComposerSteps(composer = battleUi.composer) {
  const prep = composerPrepStep(composer.prep);
  const combat = composerCombatStep(composer.combat);
  const steps = [];
  if (composer.order === "CombatFirst") {
    if (combat) steps.push(combat);
    if (prep) steps.push(prep);
  } else {
    if (prep) steps.push(prep);
    if (combat) steps.push(combat);
  }
  return steps;
}

function pushComposerHistory() {
  battleUi.history.push(JSON.parse(JSON.stringify(battleUi.composer)));
  if (battleUi.history.length > 25) battleUi.history.shift();
}

function baseContext() {
  if (battleUi.baseContext?.view) return battleUi.baseContext;
  return { candidates: state?.availableActions ?? [], view: state?.view ?? null };
}

function prepOptionContext() {
  const composer = battleUi.composer;
  if (composer.order === "CombatFirst" && composer.combat && battleUi.afterFirstContext) {
    return battleUi.afterFirstContext;
  }
  return baseContext();
}

function combatOptionContext() {
  const composer = battleUi.composer;
  if (composer.order === "PrepFirst" && composer.prep && battleUi.afterFirstContext) {
    return battleUi.afterFirstContext;
  }
  return baseContext();
}

function describeComposer(composer = battleUi.composer) {
  const order = composer.order === "CombatFirst" ? "先交战后整备" : "先整备后交战";
  let prepText = "无整备";
  if (composer.prep?.kind === "Switch") prepText = "换武器";
  else if (composer.prep?.kind === "Swap") prepText = composer.prep.targetUnitId != null
    ? `换位→${unitLabelFor(composer.prep.targetUnitId)}`
    : `移动→${composer.prep.targetPositionId}`;
  let combatText = "无交战";
  if (composer.combat?.kind === "Attack") {
    combatText = composer.combat.targetUnitId != null
      ? `攻击→${unitLabelFor(composer.combat.targetUnitId)}`
      : "攻击（自动目标）";
  } else if (composer.combat?.kind === "Skill") {
    combatText = composer.combat.targetUnitId != null
      ? `技能→${unitLabelFor(composer.combat.targetUnitId)}`
      : "技能（自动目标）";
  }
  return `${order}：${prepText}；${combatText}`;
}

function describeComposerStep(step) {
  if (!step) return "";
  if (step.actionId === "prep.switch") return "换武器";
  if (step.actionId === "prep.swap") return step.targetUnitId != null
    ? `换位 → ${unitLabelFor(step.targetUnitId)}`
    : `移动 → ${step.targetPositionId}`;
  if (step.actionId === "combat.attack") {
    return step.targetUnitId != null ? `攻击 → ${unitLabelFor(step.targetUnitId)}` : "攻击（自动目标）";
  }
  if (step.actionId === "combat.use_skill") {
    return `技能实例 ${step.skillInstanceId} · 订单 ${step.skillOrderInstanceId}${step.targetUnitId != null ? ` → ${unitLabelFor(step.targetUnitId)}` : "（自动目标）"}`;
  }
  return String(step.actionId ?? "");
}

function describeComposerError(error) {
  if (!error) return "未知错误";
  if (typeof error === "string") return error;
  const head = [error.code, error.detail].filter(Boolean).join("：");
  const step = Number.isInteger(error.stepIndex) && error.stepIndex >= 0 ? `（步骤 ${error.stepIndex + 1}）` : "";
  return head ? `${head}${step}` : JSON.stringify(error);
}

async function syncComposer() {
  if (!state?.view || state.view.status !== "Active" || state.preparation || isAwaitingHandoff()) return;
  if (battleUi.syncing) return;
  const token = ++battleUi.syncingToken;
  battleUi.syncing = true;
  battleUi.error = null;
  const steps = buildComposerSteps();
  try {
    if (steps.length === 0) {
      if (state.draft && state.draft.depth > 0) {
        const rolled = await requestJson(API.draft, {
          operation: "Rollback",
          draftId: state.draft.draftId,
          depth: 0,
        });
        if (token !== battleUi.syncingToken) return;
        if (rolled?.state) state = rolled.state;
      }
      battleUi.afterFirstContext = null;
      return;
    }
    if (!state.draft?.draftId) {
      const opened = await requestJson(API.draft, { operation: "Open" });
      if (token !== battleUi.syncingToken) return;
      if (!opened?.accepted || !opened.state?.draft?.draftId) {
        battleUi.error = opened?.reject ?? { code: "DraftUnavailable" };
        return;
      }
      state = opened.state;
    }
    const draftId = state.draft.draftId;
    battleUi.draftId = draftId;
    if ((state.draft.depth ?? 0) > 0) {
      const rolled = await requestJson(API.draft, { operation: "Rollback", draftId, depth: 0 });
      if (token !== battleUi.syncingToken) return;
      if (rolled?.state) state = rolled.state;
    }
    battleUi.afterFirstContext = null;
    for (let i = 0; i < steps.length; i++) {
      const result = await requestJson(API.draft, {
        operation: "AppendStep",
        draftId,
        step: steps[i],
      });
      if (token !== battleUi.syncingToken) return;
      if (result?.state) state = result.state;
      if (!result?.accepted) {
        battleUi.error = result?.actionReject ?? result?.reject ?? { code: "Rejected" };
        return;
      }
      if (i === 0) {
        battleUi.afterFirstContext = {
          candidates: result.state?.availableActions ?? [],
          view: result.state?.draft?.view ?? result.state?.view ?? null,
        };
      }
    }
  } catch (error) {
    if (token === battleUi.syncingToken) {
      battleUi.error = { code: "NetworkError", detail: error.message };
    }
  } finally {
    if (token === battleUi.syncingToken) {
      battleUi.syncing = false;
      render();
    }
  }
}

async function submitComposer() {
  if (battleUi.submitting || battleUi.syncing || !state?.view || state.view.status !== "Active") return;
  const steps = buildComposerSteps();
  battleUi.submitting = true;
  renderActionPanel();
  try {
    if (steps.length === 0) {
      const result = await requestJson(API.intent, { kind: "SubmitPlan", plan: { steps: [] } });
      if (result?.state) state = result.state;
      if (!result?.ack?.accepted) {
        setNotice(`行动被拒绝：${rejectDescription(result?.ack?.reject, result?.ack?.actionReject)}`);
        return;
      }
      resetComposerState();
      setNotice("");
      return;
    }
    if (battleUi.error) {
      setNotice(`当前草稿预计不可提交：${describeComposerError(battleUi.error)}`);
      return;
    }
    if (state.planPreview && !state.planPreview.accepted) {
      setNotice(`当前草稿预计不可提交：${state.planPreview.reject?.code ?? "Rejected"}`);
      return;
    }
    if (!state.draft?.draftId) return;
    const result = await requestJson(API.draft, {
      operation: "Confirm",
      draftId: state.draft.draftId,
    });
    if (result?.state) state = result.state;
    if (!result?.accepted) {
      const ack = result?.ack;
      setNotice(`行动被拒绝：${rejectDescription(ack?.reject, ack?.actionReject)}（草稿仍保留）`);
      return;
    }
    resetComposerState();
    setNotice("");
  } catch (error) {
    setNotice(`提交行动失败：${error.message}`);
  } finally {
    battleUi.submitting = false;
    render();
  }
}

async function submitExtensionCandidate(candidate) {
  if (!candidate?.actionId || busy || isPublicView()) return;
  const previousRevision = state?.view?.battle?.revision;
  const step = {
    actionId: candidate.actionId,
    targetUnitId: candidate.targetUnitId ?? null,
    targetPositionId: candidate.targetPositionId ?? null,
    optionId: candidate.optionId ?? null,
    optionVersion: candidate.optionVersion ?? null,
    skillInstanceId: candidate.skillInstanceId ?? null,
    skillOrderInstanceId: candidate.skillOrderInstanceId ?? null,
  };
  await submitIntent({ kind: "SubmitPlan", plan: { steps: [step] } });
  if (state?.view?.battle?.revision !== previousRevision) {
    resetComposerState();
    render();
  }
}

function onActionPanelClick(event) {
  if (isPublicView()) return;
  const target = event.target;
  const button = target?.closest?.("button");
  if (!button || button.disabled) return;
  if (battleUi.syncing || battleUi.submitting) return;
  if (button.id === "undoDraftBtn") {
    if (!battleUi.history.length) return;
    battleUi.composer = battleUi.history.pop();
    void syncComposer();
    return;
  }
  if (button.id === "resetDraftBtn") {
    pushComposerHistory();
    battleUi.composer = { order: battleUi.composer.order, prep: null, combat: null };
    void syncComposer();
    return;
  }
  if (button.id === "submitPlanBtn") {
    void submitComposer();
    return;
  }
  if (button.dataset.extensionAction != null) {
    const candidate = battleUi.extensionCandidates?.[Number(button.dataset.extensionAction)];
    if (!candidate?.actionId) return;
    void submitExtensionCandidate(candidate);
    return;
  }
  const composer = battleUi.composer;
  if (button.dataset.actionOrder) {
    const value = button.dataset.actionOrder;
    if (composer.order === value) return;
    pushComposerHistory();
    composer.order = value;
    void syncComposer();
    return;
  }
  if (button.dataset.prepKind) {
    const kind = button.dataset.prepKind;
    const targetPositionId = kind === "Swap" ? button.dataset.prepPosition : null;
    const targetId = kind === "Swap" && button.dataset.prepTarget != null ? Number(button.dataset.prepTarget) : null;
    const current = composer.prep;
    if (kind === "None" ? current == null : current?.kind === kind
        && (current?.targetUnitId ?? null) === targetId
        && (current?.targetPositionId ?? null) === targetPositionId) return;
    pushComposerHistory();
    composer.prep = kind === "None" ? null : { kind, targetUnitId: targetId, targetPositionId };
    void syncComposer();
    return;
  }
  if (button.dataset.combatKind) {
    const kind = button.dataset.combatKind;
    const targetId = (kind === "Attack" || kind === "Skill") && button.dataset.combatTarget !== undefined
      ? Number(button.dataset.combatTarget)
      : null;
    const current = composer.combat;
    const same = kind === "None"
      ? current == null
      : current?.kind === kind
        && (current?.targetUnitId ?? null) === targetId
        && (kind !== "Skill" || (current?.skillInstanceId === button.dataset.skillInstance
          && current?.skillOrderInstanceId === button.dataset.skillPlan
          && current?.optionId === Number(button.dataset.orderId)
          && current?.optionVersion === button.dataset.orderVersion));
    if (same) return;
    pushComposerHistory();
    if (kind === "None") composer.combat = null;
    else if (kind === "Skill") {
      composer.combat = {
        kind,
        targetUnitId: targetId,
        skillInstanceId: button.dataset.skillInstance ?? "",
        skillOrderInstanceId: button.dataset.skillPlan ?? "",
        optionId: Number(button.dataset.orderId),
        optionVersion: button.dataset.orderVersion ?? "",
      };
    } else composer.combat = { kind, targetUnitId: targetId };
    void syncComposer();
  }
}

function onBoardClick(event) {
  if (isPublicView()) return;
  const target = event.target?.closest?.("[data-board-position]");
  if (!target || battleUi.syncing || battleUi.submitting) return;
  const positionId = target.dataset.boardPosition;
  const candidate = (prepOptionContext().candidates ?? []).find(item =>
    item.actionId === "prep.swap" && item.targetPositionId === positionId);
  if (!candidate) {
    setNotice("该位置已不再是当前角色的合法相邻目标，请查看最新战场状态。");
    return;
  }
  const current = battleUi.composer.prep;
  if (current?.kind === "Swap" && current.targetPositionId === positionId) return;
  pushComposerHistory();
  battleUi.composer.prep = {
    kind: "Swap",
    targetUnitId: candidate.targetUnitId ?? null,
    targetPositionId: positionId,
  };
  void syncComposer();
}

/* ---------- 战斗投影与棋盘渲染 ---------- */

function renderHeader() {
  const view = state.view;
  const metrics = view?.battle;
  const apiText = `API ${metaInfo?.apiVersion ?? view?.apiVersion ?? apiVersion ?? "-"}`;
  const apiPill = $("apiVersionPill");
  if (apiPill) {
    apiPill.textContent = apiText;
    apiPill.title = metaInfo
      ? `内容 ${metaInfo.content?.contentVersion ?? "-"} · ${metaInfo.content?.contentHash ?? ""}`
      : "";
  }
  const statusPill = $("matchStatusPill");
  if (statusPill) {
    statusPill.textContent = `对局状态 ${STATUS_LABELS[view?.status] ?? view?.status ?? "—"}`;
    statusPill.className = "pill" + (view?.status === "Faulted" ? " danger" : "");
  }
  const phasePill = $("phasePill");
  if (phasePill) {
    const phaseId = view?.battle?.phase;
    phasePill.textContent = phaseId == null || phaseId === "" ? "阶段节点 —" : `阶段节点 ${phaseId}`;
    phasePill.className = "pill" + (phaseId != null && phaseId !== "" ? " accent" : "");
  }
  $("roundPill").textContent = metrics ? `回合 ${metrics.round}` : "回合 —";
  $("tickPill").textContent = metrics ? `Tick ${metrics.worldTick}` : "Tick —";
  $("revisionPill").textContent = metrics ? `Rev ${metrics.revision}` : "Rev —";
  const viewerSide = state.hotSeat ? (state.activeSeat ?? "Player0") : (view?.viewer === "Player1" ? "Player1" : "Player0");
  $("viewerPill").textContent = isPublicView() ? "视角 公开观战" : `视角 ${sideLabel(viewerSide)}${state.hotSeat ? " · 热座" : ""}`;
  updatePublicViewControl();
  updateMetaDisplay();
}

function renderBoard() {
  const root = $("board");
  if (!root || !state.view) return;
  const battle = state.view.battle;
  const positions = [...(battle.positions ?? battleUi.battlefield?.positions ?? [])].sort((a, b) => a.cell - b.cell);
  const ownById = new Map((state.view.ownUnits ?? []).map((unit) => [unit.unitId, unit]));
  const prepCandidates = prepOptionContext().candidates ?? [];
  const positionActions = new Map(prepCandidates
    .filter((candidate) => candidate.actionId === "prep.swap" && candidate.targetPositionId)
    .map((candidate) => [candidate.targetPositionId, candidate]));
  const canChoosePosition = battle.pendingUnitId != null
    && state.view.status === "Active"
    && !isAwaitingHandoff()
    && !battleUi.syncing && !battleUi.submitting;
  const parts = [];
  for (const position of positions) {
    const cell = position.cell;
    const unit = battle.units.find((item) => item.cell === cell);
    const sideClass = position.side === "Player1" ? "side1" : "side0";
    if (!unit) {
      const action = canChoosePosition ? positionActions.get(position?.id) : null;
      const actionButton = action
        ? `<button type="button" class="position-action move" data-board-position="${htmlEscape(action.targetPositionId)}">移动到此空位</button>`
        : "";
      parts.push(`<div class="cell ${sideClass} empty ${action ? "position-target move-target" : ""}" data-position-id="${htmlEscape(position?.id ?? "")}"><span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? "—")}</span><span>空位</span>${actionButton}</div>`);
      continue;
    }
    const roleText = roleDisplayName(unit.roleId, unit.roleName);
    const pending = battle.pendingUnitId === unit.unitId;
    const full = unit.tickTarget > 0 && unit.progress >= unit.tickTarget;
    const hpPercent = unit.maxHp > 0 ? Math.max(0, Math.min(100, Math.round(unit.hp / unit.maxHp * 100))) : 0;
    const tickPercent = unit.tickTarget > 0 ? Math.max(0, Math.min(100, Math.round(unit.progress / unit.tickTarget * 100))) : 0;
    const badges = [`<span class="badge">${sideLabel(unit.side)}</span>`];
    if (unit.dead) badges.push(`<span class="badge danger">阵亡</span>`);
    else if (pending) badges.push(`<span class="badge gold">待行动</span>`);
    else if (unit.acted) badges.push(`<span class="badge">已行动</span>`);
    else if (full) badges.push(`<span class="badge gold">满格</span>`);
    const own = ownById.get(unit.unitId);
    const currentText = unit.currentWeaponId ? htmlEscape(weaponName(unit.currentWeaponId)) : "徒手";
    const revealed = unit.revealedWeaponIds ?? [];
    let reserveText;
    let reserveClass = "weapon-line";
    if (own?.reserveWeaponId) {
      reserveText = `${htmlEscape(weaponName(own.reserveWeaponId))}${revealed.includes(own.reserveWeaponId) ? "（已公开）" : "（仅己方可见）"}`;
    } else if (revealed.length) {
      const names = revealed.filter((id) => id !== unit.currentWeaponId).map((id) => weaponName(id));
      reserveText = names.length ? `${htmlEscape(names.join("、"))}（已公开）` : "—";
    } else if (unit.hasHiddenReserve) {
      reserveText = "暗置（未公开）";
      reserveClass = "weapon-hidden";
    } else {
      reserveText = "—";
    }
    const positionAction = canChoosePosition ? positionActions.get(position?.id) : null;
    const positionActionButton = positionAction
      ? `<button type="button" class="position-action swap" data-board-position="${htmlEscape(positionAction.targetPositionId)}">与此角色交换位置</button>`
      : "";
    parts.push(`<div class="cell ${sideClass} ${pending ? "pending" : ""} ${positionAction ? "position-target swap-target" : ""}" data-position-id="${htmlEscape(position?.id ?? unit.positionId ?? "")}">
      <span class="cellnum">格位 ${cell} · ${htmlEscape(position?.id ?? unit.positionId ?? "")}</span>
      <div class="unit-card ${unit.dead ? "dead" : ""}">
        <div class="unit-top"><span class="unit-name">${htmlEscape(roleText)}</span><span class="unit-owner">${sideLabel(unit.side)}</span></div>
        <div class="unit-persona">单位 #${unit.unitId}${unit.roleId ? ` · ${htmlEscape(unit.roleId)}` : ""}</div>
        <div class="unit-badges">${badges.join("")}</div>
        <div class="bar-label"><span>HP ${unit.hp}/${unit.maxHp} · 物甲 ${unit.physicalArmor ?? 0}/${unit.maxPhysicalArmor ?? 0} · 魔甲 ${unit.magicArmor ?? 0}/${unit.maxMagicArmor ?? 0}</span><span>${unit.dead ? "阵亡" : ""}</span></div>
        <div class="bar hp"><i class="${hpPercent <= 35 ? "low" : ""}" style="width:${hpPercent}%"></i></div>
        <div class="bar-label"><span>行动条 ${unit.progress}/${unit.tickTarget}</span><span>${unit.acted ? "已行动" : full ? "满格" : ""}</span></div>
        <div class="bar tick"><i class="${unit.acted ? "acted" : full ? "done" : ""}" style="width:${tickPercent}%"></i></div>
        <div class="weapon-line"><span class="label">当前</span> ${currentText}</div>
        <div class="${reserveClass}"><span class="label">备用</span> ${reserveText}</div>
      </div>
      ${positionActionButton}
    </div>`);
  }
  root.innerHTML = parts.join("");
}

function renderPreviewBox() {
  const composer = battleUi.composer;
  const steps = buildComposerSteps(composer);
  const lines = [];
  lines.push(`<div class="preview-line"><b>计划：</b>${htmlEscape(describeComposer(composer))}</div>`);
  const combatCtx = combatOptionContext();
  const actor = combatCtx.view?.battle?.units?.find((unit) => unit.unitId === battleUi.pendingId);
  if (actor) {
    const weapon = actor.currentWeaponId ? weaponName(actor.currentWeaponId) : "徒手";
    const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === battleUi.pendingId);
    const profile = ownActor?.currentWeapon;
    const profileText = profile
      ? `（${profile.targetMode === "Group" ? "群体" : profile.targetMode === "Random" ? "随机" : "单体"} 射程${profile.range}，伤害面板 ${describeDamagePanel(profile)}，段数 ${profile.hitCount}）`
      : "";
    lines.push(`<div class="preview-line"><b>交战视角：</b>格位 ${actor.cell} · 当前武器 ${htmlEscape(weapon)}${htmlEscape(profileText)}</div>`);
  }
  if (battleUi.error) {
    return `<div class="preview-box error"><div class="preview-title">预览拒绝</div><div>${htmlEscape(describeComposerError(battleUi.error))}</div>${lines.join("")}</div>`;
  }
  if (steps.length === 0) {
    lines.push(`<div class="preview-line muted">当前草稿：无行动（空过，不占锁槽，直接结束本次行动）。</div>`);
  } else if (state.planPreview) {
    if (!state.planPreview.accepted) {
      const rej = state.planPreview.reject;
      const stepText = rej && rej.stepIndex >= 0 ? `（步骤 ${rej.stepIndex + 1}）` : "";
      lines.push(`<div class="callout danger">预计拒绝：${htmlEscape(rej?.code ?? "Rejected")}${stepText}</div>`);
    } else {
      lines.push(`<div class="callout">预计校验通过：共 ${steps.length} 步。</div>`);
    }
    for (const stepPreview of state.planPreview.steps ?? []) {
      const step = (state.draft?.steps ?? steps)[stepPreview.stepIndex] ?? steps[stepPreview.stepIndex];
      const lock = stepPreview.lockSlot ? (LOCK_SLOT_LABELS[stepPreview.lockSlot] ?? stepPreview.lockSlot) : "—";
      let detail = "";
      if (stepPreview.reject) {
        detail = `<div class="muted small">预计拒绝：${htmlEscape(stepPreview.reject.code)}</div>`;
      } else if ((stepPreview.effects ?? []).length) {
        detail = `<div class="muted small">预计：${htmlEscape(stepPreview.effects.map(previewEffectDescription).join("；"))}</div>`;
      }
      lines.push(`<div class="preview-line">第 ${stepPreview.stepIndex + 1} 步 [${htmlEscape(lock)}] ${htmlEscape(describeComposerStep(step))}${detail}</div>`);
    }
    const effects = (state.planPreview.steps ?? []).flatMap((step) => step.effects ?? []);
    if (effects.some((effect) => effect.kind === "RandomChoice")) {
      lines.push(`<div class="callout warn">随机部分：结算时由服务端随机源决定；预览不消耗随机数、不预支随机结果。</div>`);
    }
  } else {
    lines.push(`<div class="muted small">${battleUi.syncing ? "正在刷新服务端预览…" : "等待服务端预览…"}</div>`);
  }
  const hasError = Boolean(battleUi.error || (state.planPreview && !state.planPreview.accepted));
  return `<div class="preview-box${hasError ? " error" : ""}"><div class="preview-title">${battleUi.syncing ? "服务端预览（刷新中…）" : "服务端预览（只读）"}</div>${lines.join("")}</div>`;
}


function renderActionPanel() {
  const panel = $("actionPanel");
  const banner = $("pendingBanner");
  if (!panel) return;
  const view = state.view;
  if (!view) { panel.innerHTML = ""; if (banner) banner.hidden = true; return; }
  const status = view.status;
  if (isPublicView()) {
    if (banner) banner.hidden = true;
    panel.replaceChildren(el("div", "idle-card", "公开观战视角为只读：只能查看公开棋盘、事件与遥测，不能编排或提交行动。"));
    return;
  }
  if (status === "Completed") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">对局已结束。查看下方结果，或在「对局与回放」中开始新对局 / 导入回放。</div>`;
    return;
  }
  if (status === "Faulted") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="error-card">会话已故障隔离：不能继续推进或提交。可在「对局与回放」开始新对局或导入回放。</div>`;
    return;
  }
  if (status === "Paused") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">会话处于历史暂停状态；本页不提供控制端点，请开始新对局或导入回放。</div>`;
    return;
  }
  if (status !== "Active") {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">等待会话进入可行动状态。</div>`;
    return;
  }
  if (isAwaitingHandoff()) {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">请先完成设备交接。</div>`;
    return;
  }
  const pendingId = view.battle.pendingUnitId;
  if (pendingId == null) {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">行动条推进中：${battleUi.autoTick
      ? `页面每 ${battleUi.tickSpeed} ms 显式提交一次 <code>AdvanceTick</code>（宿主表现层定时，可暂停 / 调速）`
      : "自动推进已暂停，点击「继续推进」或「推进 1 tick」"}。产生满格单位后世界暂停并等待该方指派行动。</div>`;
    return;
  }
  const pendingUnit = view.battle.units.find((unit) => unit.unitId === pendingId);
  if (!pendingUnit) {
    if (banner) banner.hidden = true;
    panel.innerHTML = `<div class="error-card">待行动单位不在当前快照中。</div>`;
    return;
  }
  const branchView = state.draft?.view ?? view;
  const branchActor = branchView.battle.units.find((unit) => unit.unitId === pendingId) ?? pendingUnit;
  const roleText = roleDisplayName(branchActor.roleId, branchActor.roleName);
  const branchWeapon = branchActor.currentWeaponId ? weaponName(branchActor.currentWeaponId) : "徒手";
  if (banner) {
    banner.hidden = false;
    banner.innerHTML = `<b>待指派行动</b>：${htmlEscape(roleText)}（${sideLabel(pendingUnit.side)}）· 格位 ${branchActor.cell} · 当前武器 ${htmlEscape(branchWeapon)} · 行动条 ${branchActor.progress}/${branchActor.tickTarget}`;
  }

  const composer = battleUi.composer;
  const disabled = battleUi.syncing || battleUi.submitting ? " disabled" : "";
  const orderButtons = [["PrepFirst", "先整备后交战"], ["CombatFirst", "先交战后整备"]].map(([value, label]) =>
    `<button type="button" class="btn subtle ${composer.order === value ? "sel" : ""}" data-action-order="${value}"${disabled}>${label}</button>`
  ).join("");

  const prepCtx = prepOptionContext();
  const prepCandidates = prepCtx.candidates ?? [];
  const hasSwitch = prepCandidates.some((candidate) => candidate.actionId === "prep.switch");
  const swapPositions = [...new Map(prepCandidates
    .filter((candidate) => candidate.actionId === "prep.swap" && candidate.targetPositionId)
    .map((candidate) => [candidate.targetPositionId, candidate])).values()];
  let prepHtml = `<button type="button" class="btn subtle ${composer.prep == null ? "sel" : ""}" data-prep-kind="None"${disabled}>无整备</button>`;
  if (hasSwitch) {
    prepHtml += `<button type="button" class="btn subtle ${composer.prep?.kind === "Switch" ? "sel" : ""}" data-prep-kind="Switch"${disabled}>换武器</button>`;
  }
  for (const candidate of swapPositions) {
    const targetId = candidate.targetUnitId ?? null;
    const positionId = candidate.targetPositionId;
    const active = composer.prep?.kind === "Swap" && composer.prep.targetPositionId === positionId;
    const label = targetId != null
      ? `换位 → ${htmlEscape(unitLabelFor(targetId, prepCtx.view))}`
      : `移动 → 空位 ${htmlEscape(positionId)}`;
    prepHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-prep-kind="Swap" data-prep-position="${htmlEscape(positionId)}" ${targetId != null ? `data-prep-target="${targetId}"` : ""}${disabled}>${label}</button>`;
  }

  const combatCtx = combatOptionContext();
  const combatCandidates = combatCtx.candidates ?? [];
  const knownActionIds = new Set(["prep.swap", "prep.switch", "combat.attack", "combat.use_skill"]);
  const extensionContext = baseContext();
  battleUi.extensionCandidates = (extensionContext.candidates ?? [])
    .filter(candidate => candidate.actionId && !knownActionIds.has(candidate.actionId));
  const extensionHtml = battleUi.extensionCandidates.map((candidate, index) => {
    const targetLabel = candidate.targetUnitId != null
      ? " → " + unitLabelFor(candidate.targetUnitId, extensionContext.view)
      : candidate.targetPositionId
        ? " → " + candidate.targetPositionId
        : "";
    return `<button type="button" class="btn subtle" data-extension-action="${index}"${disabled}>${htmlEscape(candidate.actionId + targetLabel)}</button>`;
  }).join("");
  const attackCandidates = combatCandidates.filter((candidate) => candidate.actionId === "combat.attack");
  const skillCandidates = combatCandidates.filter((candidate) => candidate.actionId === "combat.use_skill");
  let combatHtml = `<button type="button" class="btn subtle ${composer.combat == null ? "sel" : ""}" data-combat-kind="None"${disabled}>无交战操作</button>`;
  if (!attackCandidates.length) {
    combatHtml += `<span class="option-label">攻击：射程内没有合法敌人</span>`;
  } else {
    const seen = new Set();
    for (const candidate of attackCandidates) {
      const targetId = candidate.targetUnitId ?? null;
      const key = `attack:${targetId ?? "auto"}`;
      if (seen.has(key)) continue;
      seen.add(key);
      const active = composer.combat?.kind === "Attack" && (composer.combat.targetUnitId ?? null) === targetId;
      if (targetId == null) {
        const ownActor = combatCtx.view?.ownUnits?.find((unit) => unit.unitId === pendingId);
        const mode = ownActor?.currentWeapon?.targetMode ?? "Single";
        const modeLabel = mode === "Random"
          ? "随机攻击（自动选取射程内目标）"
          : mode === "Group" ? "群体攻击（射程内全部敌人）" : "攻击";
        combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack"${disabled}>${modeLabel}</button>`;
      } else {
        combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Attack" data-combat-target="${targetId}"${disabled}>攻击 → ${htmlEscape(unitLabelFor(targetId, combatCtx.view))}</button>`;
      }
    }
  }
  if (!skillCandidates.length) {
    combatHtml += `<span class="option-label">技能：当前武器无可用技能或无合法目标</span>`;
  } else {
    const seenSkill = new Set();
    for (const candidate of skillCandidates) {
      const targetId = candidate.targetUnitId ?? null;
      const skill = candidate.skill;
      const key = `skill:${candidate.skillInstanceId ?? "?"}:${candidate.skillOrderInstanceId ?? "?"}:${targetId ?? "auto"}`;
      if (seenSkill.has(key)) continue;
      seenSkill.add(key);
      const active = composer.combat?.kind === "Skill"
        && composer.combat.skillInstanceId === candidate.skillInstanceId
        && composer.combat.skillOrderInstanceId === candidate.skillOrderInstanceId
        && (composer.combat.targetUnitId ?? null) === targetId;
      const effectWord = skill?.effect === "Heal" ? "治疗" : "伤害";
      const skillLabel = skill ? `${skill.name}（${effectWord} ${skill.value} · 射程 ${skill.range}）` : "主动技能";
      const orderInfo = findSkillOrderInstance(combatCtx.view, candidate.skillInstanceId, candidate.skillOrderInstanceId);
      const planLabel = orderInfo?.order ? ` · 订单需求 ${orderInfo.order.totalJars} Jar · 触发 Lv.${orderInfo.order.resolvedLevel}` : "";
      const choiceLabel = `技能·${skillLabel}（订单 ${candidate.skillOrderInstanceId ?? "-"}${planLabel}）`;
      const label = targetId == null ? choiceLabel : `${choiceLabel} → ${unitLabelFor(targetId, combatCtx.view)}`;
      combatHtml += `<button type="button" class="btn subtle ${active ? "sel" : ""}" data-combat-kind="Skill" data-skill-instance="${htmlEscape(candidate.skillInstanceId ?? "")}" data-skill-plan="${htmlEscape(candidate.skillOrderInstanceId ?? "")}" data-order-id="${candidate.optionId ?? ""}" data-order-version="${htmlEscape(candidate.optionVersion ?? "")}"${targetId != null ? ` data-combat-target="${targetId}"` : ""}${disabled}>${htmlEscape(label)}</button>`;
    }
  }

  const steps = buildComposerSteps(composer);
  const canSubmit = !battleUi.syncing && !battleUi.submitting && !battleUi.error
    && (steps.length === 0 || Boolean(state.planPreview?.accepted));
  const historyDisabled = battleUi.history.length === 0 || battleUi.syncing || battleUi.submitting ? " disabled" : "";
  panel.innerHTML = `<div class="action-card">
    <div class="action-unit-row">
      <div><span class="who">${htmlEscape(roleText)}</span>
        <span class="meta">${sideLabel(pendingUnit.side)} · 格位 ${branchActor.cell} · HP ${branchActor.hp}/${branchActor.maxHp} · 当前 ${htmlEscape(branchWeapon)} · 行动条 ${branchActor.progress}/${branchActor.tickTarget}</span>
      </div>
      <span class="pill accent">两把行动锁</span>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>① 执行顺序</span><span class="sub">两把锁都占用时决定先后；只占一把时无影响</span></div>
      <div class="option-row">${orderButtons}</div>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>② 整备锁（至多一项）</span><span class="sub">位置交换 / 空位移动 / 换武器三选一；也可直接点击战场高亮目标</span></div>
      <div class="option-row">${prepHtml}</div>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>③ 交战锁（至多一项）</span><span class="sub">攻击 / 技能互斥；技能由其技能实例的订单槽交付触发</span></div>
      <div class="option-row">${combatHtml}</div>
    </div>
    ${extensionHtml ? `<div class="lock-group"><div class="lock-title"><span>扩展能力端口</span><span class="sub">由 Authority 提供；保留原始 action id 并直接转发候选参数</span></div><div class="option-row">${extensionHtml}</div></div>` : ""}
    ${renderPreviewBox()}
    <div class="draft-actions">
      <button type="button" class="btn subtle" id="undoDraftBtn"${historyDisabled}>撤销草稿改动</button>
      <button type="button" class="btn subtle" id="resetDraftBtn"${battleUi.syncing || battleUi.submitting ? " disabled" : ""}>清空草稿</button>
      <button type="button" class="btn primary" id="submitPlanBtn"${canSubmit ? "" : " disabled"}>${battleUi.submitting ? "提交中…" : "提交行动 · 结算"}</button>
      <span class="muted small">当前草稿：${htmlEscape(describeComposer(composer))}</span>
    </div>
  </div>`;
}

function renderSideSummary() {
  const root = $("sideSummary");
  if (!root) return;
  if (!state.view || state.preparation) { root.innerHTML = ""; return; }
  const view = state.view;
  const info = `<div class="summary-card">
    <h3>对局信息</h3>
    <div class="kv"><span>随机种子</span><b>${htmlEscape(state.seed ?? lastSeed ?? "—")}</b></div>
    <div class="kv"><span>内容版本</span><code>${htmlEscape(metaInfo?.content?.contentVersion ?? "—")}</code></div>
    <div class="kv"><span>修订号</span><b>${view.battle.revision}</b></div>
    <div class="kv"><span>当前视角</span><b>${isPublicView() ? "公开观战" : sideLabel(state.hotSeat ? (state.activeSeat ?? "Player0") : (view.viewer === "Player1" ? "Player1" : "Player0"))}${state.hotSeat && !isPublicView() ? "（热座）" : ""}</b></div>
  </div>`;
  const sides = ["Player0", "Player1"].map((side, index) => {
    const units = view.battle.units.filter((unit) => unit.side === side).sort((a, b) => a.cell - b.cell);
    const unitsHtml = units.length
      ? units.map((unit) => `<div class="side-unit ${unit.dead ? "dead" : ""}"><span>${htmlEscape(roleDisplayName(unit.roleId, unit.roleName))} · 格${unit.cell}</span><span class="muted">HP ${unit.hp}/${unit.maxHp} · ${unit.acted ? "已行动" : `进度 ${unit.progress}/${unit.tickTarget}`}</span></div>`).join("")
      : `<div class="muted small">尚未上阵</div>`;
    return `<div class="side-card side-${index}"><h3>${sideLabel(side)}</h3><div class="side-units">${unitsHtml}</div></div>`;
  }).join("");
  const conceptIds = state.concepts?.ids ?? {};
  const conceptSignatures = state.concepts?.signatures ?? {};
  const conceptRows = CONCEPT_SLOTS.map((slot) => {
    const id = conceptIds[slot.id] ?? "—";
    const signature = conceptSignatures[slot.id] ?? "—";
    return `<div class="kv"><span>${htmlEscape(slot.label)}</span><b title="${htmlEscape(signature)}">${htmlEscape(id)}</b></div>`;
  }).join("");
  const concepts = `<details class="rules-card">
    <summary>本局概念与阶段图</summary>
    <div class="kv"><span>阶段节点</span><b>${htmlEscape(view.battle.phase ?? "—")}</b></div>
    <div class="kv"><span>回放摘要</span><code>${htmlEscape(String(state.replayDigest ?? "—").slice(0, 16))}</code></div>
    ${conceptRows}
    <p class="helper">胜负、结算、运动、节奏与可见性等策略由上述概念编译进内核；可用行动由权威候选给出。</p>
  </details>`;
  root.innerHTML = `${info}<div class="side-summary-grid">${sides}</div>${concepts}`;
}

function renderDomainPanel() {
  const root = $("domain");
  const panel = $("domainPanel");
  if (!root || !panel) return;
  const view = state.view;
  const visible = Boolean(view && !state.preparation);
  panel.hidden = !visible;
  root.replaceChildren();
  if (!visible) return;
  const branch = state.draft?.view ?? view;
  appendOwnDomains(root, branch);
}

function renderResultPanel() {
  const panel = $("resultPanel");
  if (!panel) return;
  const view = state.view;
  const done = view?.status === "Completed";
  panel.hidden = !done;
  if (!done) return;
  const battle = view.battle;
  $("resultTitle").textContent = "对局结束";
  const digest = state.replayDigest ? ` · 回放摘要 ${String(state.replayDigest).slice(0, 16)}…` : "";
  $("resultText").textContent = `结果 ${battle.outcome ?? "—"} · 第 ${battle.round} 回合 · Tick ${battle.worldTick} · 修订号 ${battle.revision} · 随机种子 ${state.seed ?? lastSeed ?? "—"}${digest}`;
}

const eventTimeline = {
  query: "",
  category: "all",
  followLatest: true,
};

const EVENT_CATEGORY_KINDS = {
  combat: new Set([
    "ActionConsumed", "ActionStepExecuted", "ActionSkipped", "DamageDealt", "Healed",
    "UnitDied", "UnitsSwapped", "UnitMoved", "UnitAdvanced", "WeaponSwitched", "WeaponConsumed",
  ]),
  orders: new Set([
    "OrderActionResolved", "OrderStageReached", "AssemblyChanged",
    "ProducerDeliveryBlocked", "WorkbenchRuntimeBlocked",
  ]),
};

function eventCategory(kind) {
  if (EVENT_CATEGORY_KINDS.combat.has(kind)) return "combat";
  if (EVENT_CATEGORY_KINDS.orders.has(kind)) return "orders";
  return "system";
}

function renderEvents({ stateUpdated = false } = {}) {
  const log = $("eventLog");
  const previousScrollTop = log?.scrollTop ?? 0;
  const pill = $("eventCountPill");
  const events = state?.events ?? [];
  const query = eventTimeline.query.trim().toLocaleLowerCase();
  const recent = query ? events : events.slice(-200);
  const filtered = recent.filter((event) => {
    if (eventTimeline.category !== "all" && eventCategory(event.kind) !== eventTimeline.category) return false;
    if (!query) return true;
    const searchable = [
      EVENT_LABELS[event.kind] ?? event.kind,
      formatEvent(event),
      event.sequence,
      event.revision,
      event.round,
      event.worldTick,
      event.unitId,
      event.targetUnitId,
    ].filter(value => value != null).join(" ").toLocaleLowerCase();
    return searchable.includes(query);
  });
  if (pill) {
    pill.textContent = query || eventTimeline.category !== "all"
      ? `${filtered.length} / ${recent.length} 条`
      : `${events.length} 条`;
    pill.setAttribute("aria-label", `当前显示 ${filtered.length} 条，最近事件 ${recent.length} 条，总计 ${events.length} 条`);
  }
  if (!log) return;
  if (!recent.length) {
    log.innerHTML = `<div class="empty-state">暂无事件。准备锁定、翻开、tick 与战斗行动会按时间顺序记录在这里。</div>`;
    return;
  }
  if (!filtered.length) {
    log.innerHTML = `<div class="empty-state">没有符合当前条件的事件。试试其他关键词或切换事件类型。</div>`;
    return;
  }
  log.innerHTML = filtered.map((event) => {
    const tone = EVENT_TONES[event.kind] ? ` ${EVENT_TONES[event.kind]}` : "";
    const cause = event.causeSequence != null
      ? ` <button type="button" class="cause-link" data-cause-sequence="${event.causeSequence}" aria-label="定位起因事件 ${event.causeSequence}">起因 #${event.causeSequence}</button>`
      : "";
    const meta = [`Rev ${event.revision}`];
    if (event.round != null) meta.push(`回合 ${event.round}`);
    if (event.worldTick != null) meta.push(`Tick ${event.worldTick}`);
    return `<article class="event-item${tone}" id="event-${event.sequence}" data-event-category="${eventCategory(event.kind)}" tabindex="-1">
      <div class="event-heading">
        <span class="event-seq">#${event.sequence}</span>
        <span class="event-kind">${htmlEscape(EVENT_LABELS[event.kind] ?? event.kind)}</span>
        <span class="event-meta">${htmlEscape(meta.join(" · "))}</span>
      </div>
      <div class="event-text">${htmlEscape(formatEvent(event))}${cause}</div>
    </article>`;
  }).join("");
  if (stateUpdated && eventTimeline.followLatest) log.scrollTop = log.scrollHeight;
  else log.scrollTop = previousScrollTop;
}

function renderBattleHandoff() {
  const overlay = $("handoverOverlay");
  if (!overlay) return;
  const awaiting = isAwaitingHandoff();
  overlay.hidden = !awaiting;
  if (!awaiting) return;
  cancelAutoTick();
  const nextSeat = state.pendingSeat;
  const pendingId = state.view?.battle?.pendingUnitId ?? null;
  const unit = (state.view?.battle?.units ?? []).find((item) => item.unitId === pendingId);
  $("handoverTitle").textContent = `请将设备交给${sideLabel(nextSeat)}`;
  $("handoverText").textContent = unit
    ? `轮到${sideLabel(nextSeat)}行动：${roleDisplayName(unit.roleId, unit.roleName)}（单位 #${unit.unitId}，格位 ${unit.cell}）已满格待指派。交接期间页面只保留公开战场；点击确认后由该席接手视角。`
    : `轮到${sideLabel(nextSeat)}行动。点击确认后由该席接手视角。`;
}

function updatePublicViewControl() {
  const button = $("togglePublicViewBtn");
  if (!button) return;
  const view = state?.view;
  const automaticHandoffView = view?.viewer === "Spectator" && !publicViewMode;
  button.hidden = !view?.battle || automaticHandoffView;
  button.textContent = publicViewMode ? "返回席位视角" : "切换公开视角";
  button.disabled = busy || !view?.battle || automaticHandoffView;
}

function updateBattleControls() {
  updatePublicViewControl();
  const autoBtn = $("autoTickBtn");
  const speed = $("tickSpeed");
  const once = $("tickOnceBtn");
  if (!autoBtn) return;
  const active = Boolean(state?.view && state.view.status === "Active" && !state.preparation);
  const pending = state?.view?.battle?.pendingUnitId != null;
  const awaiting = isAwaitingHandoff();
  autoBtn.textContent = battleUi.autoTick ? "暂停推进" : "继续推进";
  autoBtn.disabled = !active || isPublicView();
  if (speed) speed.disabled = !active || isPublicView();
  if (once) once.disabled = !active || isPublicView() || pending || awaiting || battleUi.ticking || battleUi.submitting;
  const newGame = $("newGameBtn");
  const resultNew = $("resultNewBtn");
  if (newGame) newGame.disabled = isPublicView();
  if (resultNew) resultNew.disabled = isPublicView();
  const importTranscript = $("importReplayBtn");
  if (importTranscript) importTranscript.disabled = isPublicView();
  if (isPublicView()) {
    $("actionPanel")?.querySelectorAll("button, input, select, textarea").forEach(control => {
      control.disabled = true;
    });
  }
}

function renderTelemetry() {
  const panel = $("telemetryPanel");
  const root = $("telemetrySummary");
  const report = state?.telemetry;
  if (!panel || !root) return;
  panel.hidden = !report || Boolean(state?.preparation);
  root.replaceChildren();
  if (panel.hidden) return;
  const viewer = report.viewer === "Spectator" ? "公开观众视角" : sideName(report.viewer);
  $("telemetryRevision").textContent = "Rev " + report.publicRevision;
  root.appendChild(el("div", "telemetry-meta", "基于 " + viewer + " 的已过滤投影 · 统计修订 " + report.publicRevision));
  const metrics = [["事件", report.eventCount], ["回合", report.roundCount], ["世界 Tick", report.tickCount], ["行动步骤", report.actionStepsExecuted], ["跳过步骤", report.actionStepsSkipped], ["伤害事件", report.damageEvents], ["治疗事件", report.healingEvents], ["阵亡", report.deaths], ["换位", report.swaps], ["换武器", report.weaponSwitches], ["武器消耗", report.weaponConsumptions], ["订单执行", report.orderActions], ["订单交付", report.orderActionsDelivered], ["装配变化", report.assemblyChanges]];
  const appendMetricCards = (container, entries) => {
    const grid = el("div", "telemetry-grid");
    for (const [label, value] of entries) {
      const card = el("div", "telemetry-metric");
      card.appendChild(el("span", "", label));
      card.appendChild(el("b", "", value ?? 0));
      grid.appendChild(card);
    }
    container.appendChild(grid);
  };
  appendMetricCards(root, metrics.slice(0, 4));
  if (metrics.length > 4) {
    const moreMetrics = el("details", "telemetry-breakdown");
    moreMetrics.appendChild(el("summary", "", `更多运行统计 · ${metrics.length - 4} 项`));
    appendMetricCards(moreMetrics, metrics.slice(4));
    root.appendChild(moreMetrics);
  }
  const appendBreakdown = (label, values, mapper = (key) => key) => {
    const details = el("details", "telemetry-breakdown"); details.appendChild(el("summary", "", label));
    const entries = Object.entries(values ?? {}).sort(([a], [b]) => a.localeCompare(b));
    if (!entries.length) details.appendChild(el("div", "muted small", "暂无记录。"));
    for (const [key, value] of entries) { const row = el("div", "telemetry-row"); row.appendChild(el("span", "", mapper(key))); row.appendChild(el("b", "", value)); details.appendChild(row); }
    root.appendChild(details);
  };
  appendBreakdown("事件类型分布", report.eventsByKind, (key) => EVENT_LABELS[key] ?? key);
  appendBreakdown("执行动作分布", report.actionsByKind);
  appendBreakdown("订单结果分布", report.orderOutcomes, (key) => orderStageLabel(key));
  const concepts = el("details", "telemetry-breakdown");
  concepts.appendChild(el("summary", "", "本局概念签名"));
  const ids = state?.concepts?.ids ?? {};
  const signatures = state?.concepts?.signatures ?? {};
  for (const slot of CONCEPT_SLOTS) {
    const row = el("div", "telemetry-row");
    row.appendChild(el("span", "", `${slot.label} · ${ids[slot.id] ?? "—"}`));
    row.appendChild(el("code", "", signatures[slot.id] ?? "—"));
    concepts.appendChild(row);
  }
  root.appendChild(concepts);
}
function updateReadOnlyReplayControls() {
  const available = Boolean(state?.view && !state.preparation && ["Active", "Completed"].includes(state.view.status));
  for (const id of ["openReadOnlyReplayBtn", "exportReadOnlyReplayBtn"]) {
    const control = $(id);
    if (control) control.disabled = !available;
  }
  const hint = $("readOnlyReplayHint");
  if (hint) hint.textContent = available
    ? "快照按当前席位的可见范围生成；查看和下载均为只读操作。"
    : "完成双方编成并进入战斗后可用。";
}

function renderBattle() {
  renderBoard();
  renderActionPanel();
  renderSideSummary();
  renderTelemetry();
  renderDomainPanel();
  renderResultPanel();
  updateReadOnlyReplayControls();
  updateBattleControls();
}

function render() {
  if (!state) {
    renderHandoff();
    return;
  }
  lastSeed = state.seed ?? lastSeed;
  if (state.preparation) {
    rememberCatalog(state.preparation);
    renderPreparation();
    renderBattleHandoff();
    cancelAutoTick();
    return;
  }
  syncBattleTurnFromState();
  $("prepRoot").classList.add("hidden");
  $("battleRoot").classList.remove("hidden");
  renderHeader();
  renderBattle();
  renderEvents({ stateUpdated: true });
  renderBattleWorkspace();
  renderBattleHandoff();
  scheduleAutoTick();
}

/* ---------- 自动推进与行动 ---------- */

function scheduleAutoTick() {
  cancelAutoTick();
  updateBattleControls();
  const view = state?.view;
  if (!state || state.preparation || !view || view.status !== "Active" || isPublicView()) return;
  if (isAwaitingHandoff()) return;
  if (view.battle.pendingUnitId != null) return;
  if (!battleUi.autoTick || battleUi.ticking || battleUi.submitting || battleUi.syncing) return;
  battleUi.timer = setTimeout(() => { void tickOnce(); }, battleUi.tickSpeed);
}

async function tickOnce(manual = false) {
  if (battleUi.ticking || battleUi.submitting || battleUi.syncing) return;
  const view = state?.view;
  if (!state || state.preparation || !view || view.status !== "Active" || isPublicView()) return;
  if (view.battle.pendingUnitId != null || isAwaitingHandoff()) return;
  cancelAutoTick();
  // 点击单步推进控件表示用户明确要求手动推进时间；
  // 因此先暂停自动推进，避免本次渲染后再次自动安排推进。
  if (manual) battleUi.autoTick = false;
  battleUi.ticking = true;
  updateBattleControls();
  try {
    const result = await requestJson(API.intent, { kind: "AdvanceTick" });
    if (result?.state) state = result.state;
    if (!result?.ack?.accepted) {
      setNotice(`推进被拒绝：${rejectDescription(result?.ack?.reject, result?.ack?.actionReject)}`);
      battleUi.autoTick = false;
    }
  } catch (error) {
    setNotice(`推进失败：${error.message}`);
    battleUi.autoTick = false;
  } finally {
    battleUi.ticking = false;
    render();
  }
}

/* ---------- 对局会话与回放 ---------- */

async function startNewGame() {
  if (busy || isPublicView()) return;
  const raw = $("seedInput")?.value?.trim() ?? "";
  let seed = null;
  if (raw !== "") {
    const parsed = Number(raw);
    if (!Number.isSafeInteger(parsed) || parsed < 0) {
      setNotice("种子必须是非负安全整数。");
      return;
    }
    seed = parsed;
  }
  busy = true;
  try {
    const next = await requestJson(API.newGame, { seed });
    state = next;
    publicViewMode = false;
    lastSeed = state.seed ?? null;
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    prepActiveTab = "individuals";
    prepCompositionSubTab = "identity";
    battleActiveTab = "battle";
    prepNotice = "";
    resetBattleRuntime();
    replayDocument = null;
    if ($("replayDialog")?.open) $("replayDialog").close();
    if ($("replayText")) $("replayText").value = "";
    setNotice("");
    render();
  } catch (error) {
    setNotice(`新对局失败：${error.message}`);
  } finally {
    busy = false;
    updateBattleControls();
  }
}

async function exportSessionTranscript() {
  try {
    const response = await fetch(API.exportTranscript);
    const text = await response.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* keep raw */ }
    if (!response.ok) {
      setNotice(`导出回放失败：${data?.error ?? `HTTP ${response.status}`}`);
      return;
    }
    $("replayText").value = JSON.stringify(data ?? JSON.parse(text), null, 2);
    setNotice("回放已导出到文本框。", true);
  } catch (error) {
    setNotice(`导出回放失败：${error.message}`);
  }
}

async function importSessionTranscript() {
  if (busy || isPublicView()) return;
  const raw = $("replayText")?.value?.trim() ?? "";
  if (!raw) { setNotice("请先粘贴回放 JSON。"); return; }
  let parsed;
  try { parsed = JSON.parse(raw); } catch { setNotice("回放 JSON 语法无效。"); return; }
  try {
    const response = await fetch(API.importTranscript, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(parsed),
    });
    const text = await response.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* raw */ }
    if (!response.ok) {
      setNotice(`回放被拒绝：${data?.error ?? `HTTP ${response.status}`}`);
      return;
    }
    state = data;
    lastSeed = state.seed ?? null;
    replayDocument = null;
    if ($("replayDialog")?.open) $("replayDialog").close();
    handoff = null;
    prepEditing = {};
    formationEditing = {};
    prepActiveTab = "individuals";
    prepCompositionSubTab = "identity";
    prepNotice = "";
    resetBattleRuntime();
    setNotice("回放已导入并重建对局。", true);
    render();
  } catch (error) {
    setNotice(`回放导入失败：${error.message}`);
  }
}

function toggleAutoTick() {
  if (isPublicView()) return;
  battleUi.autoTick = !battleUi.autoTick;
  renderActionPanel();
  scheduleAutoTick();
}

function changeTickSpeed(value) {
  if (isPublicView()) return;
  const parsed = Number(value);
  battleUi.tickSpeed = Number.isFinite(parsed) && parsed > 0 ? parsed : 520;
  renderActionPanel();
  scheduleAutoTick();
}

async function togglePublicView() {
  if (busy || !state?.view?.battle) return;
  const nextMode = !publicViewMode;
  busy = true;
  try {
    const url = nextMode ? API.state + "?viewer=Spectator" : API.state;
    const response = await fetch(url);
    if (!response.ok) throw new Error("HTTP " + response.status);
    const next = await response.json();
    state = next;
    publicViewMode = nextMode;
    if (publicViewMode) {
      battleUi.autoTick = false;
      cancelAutoTick();
      resetComposerState();
    }
    render();
  } catch (error) {
    setNotice("切换视角失败：" + error.message);
  } finally {
    busy = false;
    updateBattleControls();
    const button = $("togglePublicViewBtn");
    if (button) button.disabled = false;
  }
}

async function boot() {
  $("newGameBtn").addEventListener("click", () => { void startNewGame(); });
  $("togglePublicViewBtn").addEventListener("click", () => { void togglePublicView(); });
  $("resultNewBtn").addEventListener("click", () => { void startNewGame(); });
  $("exportReplayBtn").addEventListener("click", () => { void exportSessionTranscript(); });
  $("importReplayBtn").addEventListener("click", () => { void importSessionTranscript(); });
  $("openReadOnlyReplayBtn").addEventListener("click", () => { void openReplayDialog(); });
  $("exportReadOnlyReplayBtn").addEventListener("click", () => { void exportReadOnlyReplay(); });
  $("closeReplayDialogBtn").addEventListener("click", () => $("replayDialog").close());
  $("replayDialog").addEventListener("click", (event) => {
    if (event.target === $("replayDialog")) $("replayDialog").close();
  });
  $("actionPanel").addEventListener("click", onActionPanelClick);
  $("board").addEventListener("click", onBoardClick);
  $("autoTickBtn").addEventListener("click", toggleAutoTick);
  $("tickSpeed").addEventListener("change", (event) => changeTickSpeed(event.target.value));
  $("tickOnceBtn").addEventListener("click", () => { void tickOnce(true); });
  $("handoverBtn").addEventListener("click", () => { void handoffSeat(); });
  $("battleWorkspaceNav").addEventListener("click", (event) => {
    const control = event.target?.closest?.("[data-battle-tab]");
    if (!control) return;
    battleActiveTab = control.dataset.battleTab;
    renderBattleWorkspace();
  });
  $("eventLog").addEventListener("click", (event) => {
    const link = event.target?.closest?.(".cause-link");
    if (!link) return;
    const sequence = Number(link.dataset.causeSequence);
    if (Number.isFinite(sequence)) focusEventRow(sequence);
  });
  $("eventSearch").addEventListener("input", (event) => {
    eventTimeline.query = event.target.value;
    renderEvents();
  });
  $("eventCategoryFilter").addEventListener("change", (event) => {
    eventTimeline.category = event.target.value;
    renderEvents();
  });
  $("eventFollowLatest").addEventListener("change", (event) => {
    eventTimeline.followLatest = event.target.checked;
    renderEvents();
  });
  try {
    const metaResponse = await fetch(API.meta);
    if (metaResponse.ok) {
      metaInfo = await metaResponse.json();
      if (metaInfo?.apiVersion) apiVersion = metaInfo.apiVersion;
      conceptCatalog = metaInfo?.concepts ?? [];
      rememberMetaCatalog(metaInfo?.catalog);
      updateMetaDisplay();
    }
  } catch {
    // 此处失败不阻断启动；加载对局状态时会统一报告连接问题。
  }
  try {
    const response = await fetch(API.state);
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    state = await response.json();
    lastSeed = state.seed ?? null;
    render();
  } catch (error) {
    setNotice(`无法加载对局状态：${error.message}`);
  }
}

void boot();
