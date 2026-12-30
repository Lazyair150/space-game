// Composition root: owns only browser projection state, feature wiring and boot.
// All preparation, battle, domain, collection, replay and shell logic lives in
// js/features/*; no feature business logic is duplicated here.
import { $, el, button, setNotice } from "/js/core/dom.js";
import { sideName, orderStageLabel, liquidLabel, producerOutputLabel, capacityLabel, htmlEscape } from "/js/core/format.js";
import { API, requestJson, fetchReadOnlyReplay } from "/js/core/host-api.js";
import { getState, setState } from "/js/core/app-store.js";
import { describePatternSummary } from "/js/core/combat-semantics.js";
import {
  prepShapeId, prepShapeValue, prepShapeName, prepLiquidName, prepCategoryText,
  prepRequirementText, prepChannelName, prepSkillLevelsText,
  prepProducerWire, prepWorkbenchWire, prepNewOrderId, prepEditorFromSlot, prepResetLoadout,
} from "/js/features/preparation.js";
import { createApplicationShell } from "/js/features/application-shell.js";
import { createBattleCommands } from "/js/features/battle-commands.js";
import { createBattleComposer } from "/js/features/battle-composer.js";
import { attackContributionRows, buildHitTimeline, buildSkillTrace, describeDamageBreakdown, describeTargetingExplanation } from "/js/core/combat-semantics.js";
import { createBattleFeature } from "/js/features/battle.js";
import { createCharacterCollection } from "/js/features/character-collection.js";
import { createDomainFeature } from "/js/features/domain.js";
import { createPreparationCommands } from "/js/features/preparation-commands.js";
import { createPreparationEditor } from "/js/features/preparation-editor.js";
import { createPreparationFeature } from "/js/features/preparation.js";
import { createReplayFeature } from "/js/features/replay.js";
import { createSessionCommands } from "/js/features/session-commands.js";
import { CONCEPT_SLOTS, createSessionMeta } from "/js/features/session-meta.js";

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
const EXECUTION_STATE_LABELS = ["已创建", "已锁罐", "就绪", "等待工作台", "作业中", "门控", "已交付", "已中止", "失败", "提交故障"];

// Single mutable UI projection holder shared by features through injected
// getters/setters. Never duplicate these fields inside feature modules.
const ui = {
  busy: false,
  apiVersion: "-",
  lastSeed: null,
  handoff: null,
  prepNotice: "",
  prototypeCatalogFilters: { query: "", category: "all" },
  prepActiveTab: "individuals",
  prepCompositionSubTab: "identity",
  battleActiveTab: "battle",
  conceptCatalog: [],
  prepEditing: {},
  formationEditing: {},
  orderTargets: {},
  skillTargets: {},
  metaInfo: null,
  publicViewMode: false,
};

const battleUi = {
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

const setBusy = value => { ui.busy = value; };
const setPrepNotice = value => { ui.prepNotice = value; };
const getBusy = () => ui.busy;
const getPrepNotice = () => ui.prepNotice;
const getPrepEditing = () => ui.prepEditing;
const setPrepEditing = value => { ui.prepEditing = value; };

// Hoisted forwarders let earlier feature factories hold a stable render
// reference without touching the shell before it is assembled.
function render(...args) { return shell.render(...args); }
function submitPrep(...args) { return sessionCommands.submitPreparation(...args); }
function startEditingSlot(...args) { return preparationFeature.startEditingSlot(...args); }
function renderHandoff(...args) { return preparationFeature.renderHandoff(...args); }

// 1. Session metadata and content catalog (no feature cycles).
const sessionMeta = createSessionMeta({
  $, getState,
  getMetaInfo: () => ui.metaInfo,
  getApiVersion: () => ui.apiVersion,
  getConceptCatalog: () => ui.conceptCatalog,
  getBusy,
  getPublicViewMode: () => ui.publicViewMode,
  battleUi,
});
const {
  isPublicView, updateMetaDisplay, conceptOptions, conceptDescriptor,
  seatDisplayName, rememberCatalog, rememberMetaCatalog, weaponName, roleDisplayName,
  sideLabel, unitLabelFor, isAwaitingHandoff, cancelAutoTick,
  updateBattleControls, updateReadOnlyReplayControls,
} = sessionMeta;

// 2. Battle composition and domain projection.
const battleComposer = createBattleComposer({
  getBattleUi: () => battleUi, getState, isPublicView, isAwaitingHandoff,
  cancelAutoTick, unitLabelFor,
});
const {
  resetComposerState, resetBattleRuntime, syncBattleTurnFromState,
  buildComposerSteps, pushComposerHistory, baseContext, prepOptionContext,
  describeComposerError,
} = battleComposer;

const domainFeature = createDomainFeature({
  $, button, capacityLabel, el, EXECUTION_STATE_LABELS,
  focusEventRow: (...args) => replayFeature.focusEventRow(...args),
  getState, htmlEscape, liquidLabel, MODULE_KINDS, orderStageLabel,
  prepChannelName, prepShapeId, producerOutputLabel, weaponName,
  eventLabels: EVENT_LABELS,
  buildSkillTrace, describeDamageBreakdown,
});
const {
  renderEvents, renderDomainPanel, setEventQuery, setEventCategory,
  setEventFollowLatest, resetEventFilters, describeDamagePanel,
  findSkillOrderInstance, previewEffectDescription,
} = domainFeature;

const battleFeature = createBattleFeature({
  $, getBattleActiveTab: () => ui.battleActiveTab, getState,
  getMetaInfo: () => ui.metaInfo, getApiVersion: () => ui.apiVersion,
  getLastSeed: () => ui.lastSeed, statusLabels: STATUS_LABELS,
  isPublicView, sideLabel, updatePublicViewControl: sessionMeta.updatePublicViewControl,
  updateMetaDisplay, getBattleUi: () => battleUi, isAwaitingHandoff, cancelAutoTick,
  htmlEscape, roleDisplayName, weaponName, el, sideName, orderStageLabel,
  eventLabels: EVENT_LABELS, conceptSlots: CONCEPT_SLOTS,
  describeDamagePanel, lockSlotLabels: { Prep: "整备锁", Combat: "交战锁" },
  previewEffectDescription, unitLabelFor, findSkillOrderInstance,
  buildComposerSteps, baseContext, prepOptionContext,
  combatOptionContext: battleComposer.combatOptionContext,
  describeComposer: battleComposer.describeComposer,
  describeComposerStep: battleComposer.describeComposerStep,
  describeComposerError,
  describePatternSummary,
  attackContributionRows, buildHitTimeline, buildSkillTrace,
  describeDamageBreakdown, describeTargetingExplanation,
});
const {
  renderBattleWorkspace, renderHeader, renderBoard, renderResultPanel,
  renderSideSummary, renderBattleHandoff, renderTelemetry,
  renderActionPanel,
} = battleFeature;

const replayFeature = createReplayFeature({
  API, setState, isBusy: getBusy, isPublicView,
  onTranscriptImported: importedState => {
    ui.lastSeed = importedState.seed ?? null;
    ui.handoff = null;
    ui.prepEditing = {};
    ui.formationEditing = {};
    ui.prepActiveTab = "individuals";
    ui.prepCompositionSubTab = "identity";
    ui.prepNotice = "";
    resetBattleRuntime();
    setNotice("回放已导入并重建对局。", true);
    render();
  },
  $, el, getState, setNotice, fetchReadOnlyReplay,
  statusLabels: STATUS_LABELS, eventLabels: EVENT_LABELS, conceptSlots: CONCEPT_SLOTS,
  sideName, appendDomain: domainFeature.appendDomain, formatEvent: domainFeature.formatEvent,
  resetEventFilters, renderEvents, renderBattleWorkspace,
  getBattleActiveTab: () => ui.battleActiveTab,
  setBattleActiveTab: value => { ui.battleActiveTab = value; },
});

// 3. Preparation commands, character collection, editor and panels.
const preparationCommands = createPreparationCommands({
  getState, isBusy: getBusy, setBusy, setState,
  setPrepEditing, setPrepNotice, render,
  submitPreparation: submitPrep, requestJson, API, prepProducerWire, prepWorkbenchWire,
});
const {
  savePrepSlot, configureSkillOrders, createSkillInstance, deleteSkillInstance,
} = preparationCommands;

const sessionCommands = createSessionCommands({
  getState, setState, ui, render,
  renderHandoff,
  setNotice, updateMetaDisplay, updateBattleControls,
  seatDisplayName, sideLabel,
  onNewGame: () => replayFeature.reset(),
  requestJson, API,
});
const {
  submitConceptSelection, handoffSeat, showPrepSurface,
  submitPreparation, resumeForPreparationSeat,
} = sessionCommands;

const characterCollection = createCharacterCollection({
  getState, isBusy: getBusy, setBusy, setState,
  getPrepNotice, setPrepNotice, render, requestJson, API, isPublicView,
  prepShapeName, prepShapeId, prepLiquidName, prepChannelName,
  prepCategoryText, prepSkillLevelsText, prepRequirementText,
  describeDamagePanel, sideName, ui,
});

const preparationEditor = createPreparationEditor({
  getState, render, getPrepNotice, setPrepNotice,
  getPrepEditing, setPrepEditing, prepShapeId, prepShapeValue,
  prepShapeName, prepLiquidName, prepChannelName, producerOutputLabel,
  prepEditorFromSlot, prepResetLoadout,
  buildPrototypeCard: characterCollection.buildPrototypeCard, sideName,
  savePrepSlot, startEditingSlot,
  submitPreparation: submitPrep, configureSkillOrders, createSkillInstance, deleteSkillInstance,
});

const preparationFeature = createPreparationFeature({
  $, el, button, getState, isBusy: getBusy, showPrepSurface, seatDisplayName,
  getPrepNotice, setPrepNotice, getPrepEditing,
  getPrepActiveTab: () => ui.prepActiveTab,
  setPrepActiveTab: value => { ui.prepActiveTab = value; },
  getPrepCompositionSubTab: () => ui.prepCompositionSubTab,
  setPrepCompositionSubTab: value => { ui.prepCompositionSubTab = value; },
  render, submitPreparation: submitPrep,
  buildCharacterCollectionPanel: characterCollection.buildCharacterCollectionPanel,
  buildDraftSlot: preparationEditor.buildDraftSlot,
  conceptOptions, conceptDescriptor, submitConceptSelection,
  conceptSlots: CONCEPT_SLOTS, prepChannelName, prepSkillLevelsText,
  prepShapeName, prepLiquidName, producerOutputLabel,
  getPrototypeCatalogFilters: () => ui.prototypeCatalogFilters,
  getHandoff: () => ui.handoff, getLastSeed: () => ui.lastSeed,
  resumeForPreparationSeat, getFormationEditing: () => ui.formationEditing,
});

// 4. Battle commands and top-level shell.
const battleCommands = createBattleCommands({
  getState, setState, getBusy, setBusy, battleUi, render,
  renderActionPanel, updateBattleControls, isPublicView, isAwaitingHandoff,
  cancelAutoTick, resetComposerState, buildComposerSteps, describeComposerError,
  pushComposerHistory, prepOptionContext, requestJson, API, setNotice,
});

const shell = createApplicationShell({
  getState, setState, ui, setNotice, isPublicView,
  renderBoard, renderActionPanel, renderSideSummary, renderTelemetry,
  renderDomainPanel, renderResultPanel, renderBattleHandoff,
  renderPreparation: preparationFeature.renderPreparation,
  renderHeader, renderEvents, renderBattleWorkspace,
  renderHandoff: preparationFeature.renderHandoff,
  rememberCatalog, updateReadOnlyReplayControls, updateBattleControls,
  cancelAutoTick, syncBattleTurnFromState, scheduleAutoTick: battleCommands.scheduleAutoTick,
  resetBattleRuntime, resetComposerState, battleUi,
  onNewGame: () => replayFeature.reset(), requestJson, API,
});
const { startNewGame, togglePublicView } = shell;

async function boot() {
  $("newGameBtn").addEventListener("click", () => { void startNewGame(); });
  $("togglePublicViewBtn").addEventListener("click", () => { void togglePublicView(); });
  $("resultNewBtn").addEventListener("click", () => { void startNewGame(); });
  $("exportReplayBtn").addEventListener("click", () => { void replayFeature.exportSessionTranscript(); });
  $("importReplayBtn").addEventListener("click", () => { void replayFeature.importSessionTranscript(); });
  $("openReadOnlyReplayBtn").addEventListener("click", () => { void replayFeature.openReplayDialog(); });
  $("exportReadOnlyReplayBtn").addEventListener("click", () => { void replayFeature.exportReadOnlyReplay(); });
  $("closeReplayDialogBtn").addEventListener("click", () => $("replayDialog").close());
  $("replayDialog").addEventListener("click", (event) => {
    if (event.target === $("replayDialog")) $("replayDialog").close();
  });
  $("actionPanel").addEventListener("click", battleCommands.onActionPanelClick);
  $("board").addEventListener("click", battleCommands.onBoardClick);
  $("autoTickBtn").addEventListener("click", battleCommands.toggleAutoTick);
  $("tickSpeed").addEventListener("change", (event) => battleCommands.changeTickSpeed(event.target.value));
  $("tickOnceBtn").addEventListener("click", () => { void battleCommands.tickOnce(true); });
  $("handoverBtn").addEventListener("click", () => { void handoffSeat(); });
  $("battleWorkspaceNav").addEventListener("click", (event) => {
    const control = event.target?.closest?.("[data-battle-tab]");
    if (!control) return;
    ui.battleActiveTab = control.dataset.battleTab;
    renderBattleWorkspace();
  });
  $("eventLog").addEventListener("click", (event) => {
    const link = event.target?.closest?.(".cause-link");
    if (link) {
      const sequence = Number(link.dataset.causeSequence);
      if (Number.isFinite(sequence)) replayFeature.focusEventRow(sequence);
      return;
    }
    const trace = event.target?.closest?.(".trace-link");
    if (trace) {
      const instanceId = trace.dataset.skillTrace ?? "";
      setEventQuery(instanceId);
      const search = $("eventSearch");
      if (search) search.value = instanceId;
      renderEvents({ stateUpdated: false });
    }
  });
  $("eventSearch").addEventListener("input", (event) => {
    setEventQuery(event.target.value);
    renderEvents({ stateUpdated: false });
  });
  $("eventCategoryFilter").addEventListener("change", (event) => {
    setEventCategory(event.target.value);
    renderEvents({ stateUpdated: false });
  });
  $("eventFollowLatest").addEventListener("change", (event) => {
    setEventFollowLatest(event.target.checked);
    renderEvents({ stateUpdated: false });
  });
  try {
    const metaResponse = await fetch(API.meta, { cache: "no-store" });
    if (metaResponse.ok) {
      ui.metaInfo = await metaResponse.json();
      ui.apiVersion = ui.metaInfo?.apiVersion ?? ui.apiVersion;
      ui.conceptCatalog = ui.metaInfo?.concepts ?? [];
      rememberMetaCatalog(ui.metaInfo?.catalog);
      updateMetaDisplay();
    }
  } catch {
    // 此处失败不阻断启动；加载对局状态时会统一报告连接问题。
  }
  try {
    const response = await fetch(API.state, { cache: "no-store" });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    setState(await response.json());
    ui.lastSeed = getState()?.seed ?? null;
    render();
  } catch (error) {
    setNotice(`无法加载对局状态：${error.message}`);
  }
}

if (document.body.dataset.atbTestHooks === "true") {
  Object.defineProperty(window, "__ATB_TEST_HOOKS__", {
    configurable: false,
    enumerable: false,
    value: Object.freeze({
      get state() { return getState(); },
      get battleUi() { return battleUi; },
      get busy() { return ui.busy; },
      renderActionPanel,
      prepNewOrderId,
    }),
  });
}

void boot();
