// Application shell: top-level projection render, session restart and viewer scope toggle.
import { $ } from "../core/dom.js";

export function createApplicationShell(dependencies) {
  const { getState, setState, ui, setNotice, isPublicView,
    renderBoard, renderActionPanel, renderSideSummary, renderTelemetry, renderDomainPanel,
    renderResultPanel, renderBattleHandoff, renderPreparation, renderHeader, renderEvents,
    renderBattleWorkspace, renderHandoff, rememberCatalog, updateReadOnlyReplayControls,
    updateBattleControls, cancelAutoTick, syncBattleTurnFromState, scheduleAutoTick,
    resetBattleRuntime, resetComposerState, battleUi,
    onNewGame, requestJson, API } = dependencies;
  const stateRef = { get value() { return getState(); } };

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
  if (!stateRef.value) {
    renderHandoff();
    return;
  }
  ui.lastSeed = stateRef.value.seed ?? ui.lastSeed;
  if (stateRef.value.preparation) {
    rememberCatalog(stateRef.value.preparation);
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

/* ---------- 对局会话与回放 ---------- */

async function startNewGame() {
  if (ui.busy || isPublicView()) return;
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
  ui.busy = true;
  try {
    const next = await requestJson(API.newGame, { seed });
    setState( next);
    ui.publicViewMode = false;
    ui.lastSeed = stateRef.value.seed ?? null;
    ui.handoff = null;
    ui.prepEditing = {};
    ui.formationEditing = {};
    ui.prepActiveTab = "individuals";
    ui.prepCompositionSubTab = "identity";
    ui.battleActiveTab = "battle";
    ui.prepNotice = "";
    resetBattleRuntime();
    onNewGame();
    if ($("replayDialog")?.open) $("replayDialog").close();
    if ($("replayText")) $("replayText").value = "";
    setNotice("");
    render();
  } catch (error) {
    setNotice(`新对局失败：${error.message}`);
  } finally {
    ui.busy = false;
    updateBattleControls();
  }
}

async function togglePublicView() {
  if (ui.busy || !stateRef.value?.view?.battle) return;
  const nextMode = !ui.publicViewMode;
  ui.busy = true;
  try {
    const url = nextMode ? API.state + "?viewer=Spectator" : API.state;
    const response = await fetch(url, { cache: "no-store" });
    if (!response.ok) throw new Error("HTTP " + response.status);
    const next = await response.json();
    setState( next);
    ui.publicViewMode = nextMode;
    if (ui.publicViewMode) {
      battleUi.autoTick = false;
      cancelAutoTick();
      resetComposerState();
    }
    render();
  } catch (error) {
    setNotice("切换视角失败：" + error.message);
  } finally {
    ui.busy = false;
    updateBattleControls();
    const button = $("togglePublicViewBtn");
    if (button) button.disabled = false;
  }
}

  return { renderBattle, render, startNewGame, togglePublicView };
}
