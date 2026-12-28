// Session metadata, shared content catalog and viewer control projections.
export const CONCEPT_SLOTS = [
  { id: "battlefield", label: "场地", field: "battlefield" },
  { id: "phaseGraph", label: "阶段图", field: "phaseGraph" },
  { id: "tempo", label: "节奏", field: "tempo" },
  { id: "visibility", label: "可见性", field: "visibility" },
  { id: "ruleSet", label: "规则策略集", field: "ruleSet" },
  { id: "protocol", label: "准备协议", field: "protocol" },
];

export function createSessionMeta(dependencies) {
  const { $, getState, getMetaInfo, getApiVersion, getConceptCatalog, getBusy, getPublicViewMode, battleUi } = dependencies;
  const stateRef = { get value() { return getState(); } };

function isPublicView() {
  // 遥测投影已由 Host 按观察者范围裁剪，
  // 包括观战者。除视图标记和本地切换状态外，
  // 还应以该投影作为界面权限锁定的权威依据。
  return getPublicViewMode()
    || stateRef.value?.view?.viewer === "Spectator"
    || stateRef.value?.telemetry?.viewer === "Spectator";
}

function metaModeText() {
  if (!getMetaInfo()) return "-";
  return getMetaInfo().hotSeat ? "双人热座战斗" : "PvE（对手 AI）";
}

function updateMetaDisplay() {
  const content = $("metaContent");
  const mode = $("metaMode");
  if (content) content.textContent = getMetaInfo()?.content?.contentVersion ?? "-";
  if (mode) {
    mode.textContent = metaModeText();
    mode.className = "pill accent" + (!getMetaInfo() ? "" : getMetaInfo().hotSeat ? " hot" : " pve");
    if (getMetaInfo()) {
      mode.title = [getMetaInfo().title, getMetaInfo().scenario, getMetaInfo().note].filter(Boolean).join(" · ");
    }
  }
  updateConceptPill();
}

function conceptOptions(slot) {
  return getConceptCatalog().filter((item) => item.slot === slot);
}

function conceptDescriptor(slot, id) {
  return conceptOptions(slot).find((item) => item.id === id) ?? null;
}

function updateConceptPill() {
  const pill = $("conceptPill");
  if (!pill) return;
  const ids = stateRef.value?.concepts?.ids;
  if (!ids) { pill.textContent = "概念 —"; return; }
  const parts = ["battlefield", "phaseGraph", "ruleSet"].map((slot) => {
    const label = CONCEPT_SLOTS.find((item) => item.id === slot)?.label ?? slot;
    return `${label}:${ids[slot] ?? "—"}`;
  });
  pill.textContent = `概念 ${parts.join(" · ")}`;
  pill.title = Object.entries(stateRef.value?.concepts?.signatures ?? {})
    .map(([slot, signature]) => `${CONCEPT_SLOTS.find((item) => item.id === slot)?.label ?? slot} (${slot}): ${signature}`)
    .join("\n");
}

function seatDisplayName(seat) {
  if (seat === "Player0") return "玩家一（P0）";
  if (seat === "Player1") return "玩家二（P1）";
  return String(seat);
}

const contentCatalog = {
  weapons: new Map(),
  skills: new Map(),
  roles: new Map(),
};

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

function unitLabelFor(unitId, view = stateRef.value?.view) {
  if (unitId == null) return "—";
  const unit = (view?.battle?.units ?? []).find((item) => item.unitId === unitId);
  if (!unit) return `单位 #${unitId}`;
  return `${roleDisplayName(unit.roleId, unit.roleName)}（#${unitId}）`;
}

function isAwaitingHandoff() {
  return Boolean(
    !isPublicView()
    && stateRef.value?.hotSeat
    && stateRef.value.view?.status === "Active"
    && stateRef.value.pendingSeat
    && stateRef.value.pendingSeat !== stateRef.value.activeSeat
  );
}

function cancelAutoTick() {
  if (battleUi.timer != null) {
    clearTimeout(battleUi.timer);
    battleUi.timer = null;
  }
}

function updatePublicViewControl() {
  const button = $("togglePublicViewBtn");
  if (!button) return;
  const view = stateRef.value?.view;
  const automaticHandoffView = view?.viewer === "Spectator" && !getPublicViewMode();
  button.hidden = !view?.battle || automaticHandoffView;
  button.textContent = getPublicViewMode() ? "返回席位视角" : "切换公开视角";
  button.disabled = getBusy() || !view?.battle || automaticHandoffView;
}

function updateBattleControls() {
  updatePublicViewControl();
  const autoBtn = $("autoTickBtn");
  const speed = $("tickSpeed");
  const once = $("tickOnceBtn");
  if (!autoBtn) return;
  const active = Boolean(stateRef.value?.view && stateRef.value.view.status === "Active" && !stateRef.value.preparation);
  const pending = stateRef.value?.view?.battle?.pendingUnitId != null;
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

function updateReadOnlyReplayControls() {
  const available = Boolean(stateRef.value?.view && !stateRef.value.preparation && ["Active", "Completed"].includes(stateRef.value.view.status));
  for (const id of ["openReadOnlyReplayBtn", "exportReadOnlyReplayBtn"]) {
    const control = $(id);
    if (control) control.disabled = !available;
  }
  const hint = $("readOnlyReplayHint");
  if (hint) hint.textContent = available
    ? "快照按当前席位的可见范围生成；查看和下载均为只读操作。"
    : "完成双方编成并进入战斗后可用。";
}

  return { isPublicView, metaModeText, updateMetaDisplay, conceptOptions, conceptDescriptor, updateConceptPill, seatDisplayName, rememberCatalog, rememberMetaCatalog, weaponName, roleDisplayName, sideLabel, unitLabelFor, isAwaitingHandoff, cancelAutoTick, updatePublicViewControl, updateBattleControls, updateReadOnlyReplayControls };
}
