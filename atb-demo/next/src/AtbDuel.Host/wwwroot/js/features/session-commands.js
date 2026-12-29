// Preparation protocol session commands: concept selection, handoff, preparation writes and new-game reset.
import { $ } from "../core/dom.js";
import { CONCEPT_SLOTS } from "./session-meta.js";
import { rejectDescription } from "./battle-commands.js";

export function createSessionCommands(dependencies) {
  const { getState, setState, ui, render, renderHandoff, setNotice,
    updateMetaDisplay, updateBattleControls, seatDisplayName, sideLabel,
    onNewGame, requestJson, API } = dependencies;
  const stateRef = { get value() { return getState(); } };

function queuePreparationHandoff(seat, fromSeat, seed, purpose = "draft") {
  ui.handoff = { seat, fromSeat, seed, purpose };
  setState(null);
  ui.prepEditing = {};
  ui.formationEditing = {};
  ui.prepActiveTab = "collection";
  ui.prepCompositionSubTab = "identity";
  ui.orderTargets = {};
  ui.skillTargets = {};
  ui.prepNotice = "";
}

async function submitConceptSelection(slot, id) {
  if (ui.busy || !stateRef.value?.preparation) return;
  const previousActingSeat = stateRef.value.preparation.view?.actingSeat ?? null;
  ui.busy = true;
  try {
    const payload = { revision: stateRef.value.preparation.view.revision, [slot]: id };
    const result = await requestJson(API.concepts, payload);
    if (!result.accepted) {
      ui.prepNotice = `概念替换未接受：${result.reject ?? "未知原因"}`;
      ui.busy = false;
      render();
      return;
    }
    setState(result.state);
    ui.prepEditing = {};
    ui.formationEditing = {};
    ui.orderTargets = {};
    ui.skillTargets = {};
    ui.prepNotice = "";
    ui.busy = false;
    const nextActingSeat = stateRef.value?.preparation?.view?.actingSeat ?? null;
    if (slot === "protocol" && previousActingSeat && nextActingSeat && nextActingSeat !== previousActingSeat) {
      queuePreparationHandoff(nextActingSeat, previousActingSeat, stateRef.value.seed, "draft");
      render();
      return;
    }
    render();
    setNotice(`已切换${CONCEPT_SLOTS.find((item) => item.id === slot)?.label ?? slot}概念：${id}`, true);
  } catch (error) {
    ui.busy = false;
    ui.prepNotice = "概念替换失败：" + error.message;
    render();
  }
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
  UnknownArmor: "找不到该防具个体或它不属于当前玩家",
  DuplicateArmor: "同一防具个体不能重复装备",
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
  DuplicateOrderRequirement: "同一订单中「形状 + 液性」的组合不能重复，请修改其中一条或删除已有需求",
};

async function handoffSeat() {
  if (ui.busy || ui.publicViewMode) return;
  ui.busy = true;
  try {
    const next = await requestJson(API.handoff, {});
    setState(next);
    ui.lastSeed = stateRef.value.seed ?? ui.lastSeed;
    setNotice("");
    render();
  } catch (error) {
    setNotice("交接失败：" + error.message);
  } finally {
    ui.busy = false;
    updateBattleControls();
  }
}


function showPrepSurface(seed) {
  $("battleRoot").classList.add("hidden");
  $("prepRoot").classList.remove("hidden");
  setNotice("");
  $("apiVersionPill").textContent = `API ${ui.metaInfo?.apiVersion ?? ui.apiVersion ?? "-"}`;
  $("apiVersionPill").title = ui.metaInfo
    ? `内容 ${ui.metaInfo.content?.contentVersion ?? "-"} · ${ui.metaInfo.content?.contentHash ?? ""}`
    : "";
  $("phasePill").textContent = `准备协议 ${stateRef.value?.preparation?.view?.stage ?? "—"}`;
  $("phasePill").className = "pill accent";
  $("roundPill").textContent = "回合 —";
  $("tickPill").textContent = "Tick —";
  $("revisionPill").textContent = seed == null ? "Rev —" : `种子 ${seed}`;
  const stageSeat = stateRef.value?.preparation?.view?.actingSeat
    ?? stateRef.value?.preparation?.view?.initialActingSeat
    ?? ui.handoff?.seat
    ?? "Player0";
  $("viewerPill").textContent = `视角 ${sideLabel(stageSeat)} · 编成`;
  updateMetaDisplay();
}


function showNoticeForCurrentSurface(message, ok = false) {
  if (stateRef.value && !stateRef.value.preparation) {
    setNotice(message, ok);
    return;
  }
  ui.prepNotice = message || "";
  if (stateRef.value || ui.handoff) render();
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
  if (ui.busy) return null;
  const archiveWarning = stateRef.value?.characterCollection?.archiveWarning;
  if (archiveWarning) {
    ui.prepNotice = `个体库存存档已进入只读保护（${archiveWarning}）；编成写入已暂停，请先修复存档或指定新的存档路径。`;
    render();
    return null;
  }
  const previousActingSeat = stateRef.value?.preparation?.view?.actingSeat ?? null;
  ui.busy = true;
  let result;
  try {
    result = await requestJson(API.preparation, payload);
  } catch (error) {
    ui.prepNotice = "准备请求失败：" + error.message;
    ui.busy = false;
    render();
    return null;
  }
  ui.busy = false;
  const nextView = result.state?.preparation?.view ?? null;
  if (!result.accepted) {
    ui.prepNotice = `准备操作被拒绝：${prepRejectText(result)}`;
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
      ui.lastSeed = result.state.seed;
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

  setState(result.state);
  if (payload.operation === "BeginBattle") ui.battleActiveTab = "battle";
  ui.lastSeed = stateRef.value.seed ?? ui.lastSeed;
  if (payload.operation !== "ConfigureSkillOrders") ui.prepEditing = {};
  ui.formationEditing = {};
  ui.orderTargets = {};
  ui.skillTargets = {};
  ui.prepNotice = "";
  render();
  if (result.ack && !result.ack.accepted) {
    setNotice(`开始战斗被拒绝：${rejectDescription(result.ack.reject, result.ack.actionReject)}`);
  }
  return result;
}

async function resumeForPreparationSeat() {
  if (ui.busy || !ui.handoff) return;
  ui.busy = true;
  try {
    const response = await fetch(API.state, { cache: "no-store" });
    if (!response.ok) throw new Error("HTTP " + response.status);
    const next = await response.json();
    const view = next?.preparation?.view;
    const canDraft = view?.actingSeat === ui.handoff.seat;
    const canConfirm = view?.actingSeat == null
      && view?.canStartBattle
      && view?.initialActingSeat === ui.handoff.seat;
    if (!canDraft && !canConfirm) {
      throw new Error(`当前准备协议尚未将控制权交给${seatDisplayName(ui.handoff.seat)}`);
    }
    setState(next);
    ui.publicViewMode = false;
    ui.lastSeed = stateRef.value.seed ?? ui.lastSeed;
    ui.handoff = null;
    ui.prepEditing = {};
    ui.formationEditing = {};
    ui.prepActiveTab = canConfirm ? "concepts" : "collection";
    ui.prepCompositionSubTab = "identity";
    ui.skillTargets = {};
    ui.orderTargets = {};
    ui.prepNotice = "";
    ui.busy = false;
    render();
  } catch (error) {
    ui.busy = false;
    ui.prepNotice = "无法接手准备会话：" + error.message;
    render();
  }
}

  return { queuePreparationHandoff, submitConceptSelection, handoffSeat, showPrepSurface, showNoticeForCurrentSurface, prepRejectText, submitPreparation, resumeForPreparationSeat };
}
