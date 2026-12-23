const baseUrl = process.env.ATBDUEL_HOST_URL || "http://127.0.0.1:5188";
const debugUrl = "http://127.0.0.1:9224/json/list";
console.log("Host browser smoke starting: " + baseUrl);

async function postJson(path, body) {
  const response = await fetch(baseUrl + path, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  if (!response.ok) throw new Error(path + " returned HTTP " + response.status + ": " + await response.text());
  return response.json();
}

// Drive the deterministic fixture through the real Host API until a usable skill plan is available.
let hostState = await (await fetch(baseUrl + "/api/state")).json();
const positions = hostState.view?.battle?.positions ?? [];
if (positions.length !== 6) throw new Error("Battle projection must expose six independent positions.");
const unitsByCell = new Map((hostState.view?.battle?.units ?? []).map(unit => [unit.cell, unit.unitId]));
for (const position of positions) {
  if (!position.id || !Array.isArray(position.adjacentPositionIds)) throw new Error("Battle position is missing stable identity or explicit adjacency.");
  if ((position.occupantUnitId ?? null) !== (unitsByCell.get(position.cell) ?? null)) {
    throw new Error("Position occupancy does not match the public unit snapshot at " + position.id);
  }
}
console.log("Independent battlefield positions verified: " + positions.map(position => position.id + "=" + (position.occupantUnitId ?? "empty")).join(", "));
const ownUnit = hostState.view?.ownUnits?.[0];
if (!ownUnit?.roleInstanceId || !ownUnit.currentWeaponInstanceId || !ownUnit.reserveWeaponInstanceId) {
  throw new Error("Owner battle projection is missing stable role/current/reserve weapon instance identities.");
}
if (!ownUnit.characterSkillSlots?.length || !ownUnit.currentWeaponSkillSlots?.length || !ownUnit.reserveWeaponSkillSlots?.length) {
  throw new Error("Owner battle projection is missing role/current/reserve weapon skill capacity slots.");
}
if (!ownUnit.characterSkills?.some(skill => skill.kind === "Character") || !Array.isArray(ownUnit.reserveWeaponSkills)) {
  throw new Error("Owner battle projection did not expose installed character and reserve weapon skill instances.");
}
console.log("Owner equipment projection verified: " + ownUnit.roleInstanceId + " / " + ownUnit.currentWeaponInstanceId + " / " + ownUnit.reserveWeaponInstanceId);
let chosenCandidate = null;
for (let step = 0; step < 500 && hostState.view?.status === "Active"; step++) {
  if (hostState.awaitingHuman) {
    chosenCandidate = (hostState.availableActions ?? []).find(candidate => candidate.actionId === "combat.use_skill");
    if (chosenCandidate) break;
    const response = await postJson("/api/intent", { kind: "SubmitPlan", plan: { steps: [] } });
    hostState = response.state;
  } else {
    const response = await postJson("/api/intent", { kind: "AdvanceTick" });
    hostState = response.state;
  }
}
if (!chosenCandidate) throw new Error("Fixture did not expose a usable combat.use_skill candidate within 500 Host steps.");
if (!chosenCandidate.skillInstanceId || !chosenCandidate.skillOrderPlanId) throw new Error("Skill candidate is missing skill instance or order plan identity.");
console.log("Host API prepared a live skill-plan turn: " + chosenCandidate.skillInstanceId + " / " + chosenCandidate.skillOrderPlanId);

async function waitForPageTarget() {
  const deadline = Date.now() + 15000;
  while (Date.now() < deadline) {
    try {
      const response = await fetch(debugUrl);
      if (response.ok) {
        const targets = await response.json();
        const page = targets.find(target => target.type === "page" && target.url.startsWith(baseUrl));
        if (page?.webSocketDebuggerUrl) return page.webSocketDebuggerUrl;
      }
    } catch { /* Chromium may still be starting. */ }
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  throw new Error("Chromium did not expose the ATB Host page through DevTools.");
}

const socket = new WebSocket((await waitForPageTarget()).replace("localhost", "127.0.0.1"));
await new Promise((resolve, reject) => {
  socket.addEventListener("open", resolve, { once: true });
  socket.addEventListener("error", reject, { once: true });
});
let nextId = 0;
const pending = new Map();
socket.addEventListener("message", event => {
  const message = JSON.parse(event.data);
  if (!message.id || !pending.has(message.id)) return;
  const item = pending.get(message.id);
  clearTimeout(item.timer);
  pending.delete(message.id);
  if (message.error) item.reject(new Error(message.error.message));
  else item.resolve(message);
});
function send(method, params = {}) {
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { pending.delete(id); reject(new Error("DevTools timed out: " + method)); }, 40000);
    pending.set(id, { resolve, reject, timer });
    socket.send(JSON.stringify({ id, method, params }));
  });
}
async function evaluate(expression) {
  const response = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
  if (response.result.exceptionDetails) throw new Error(response.result.exceptionDetails.text || "Browser evaluation failed.");
  return response.result.result.value;
}

try {
  await send("Page.enable");
  await send("Runtime.enable");
  // The page was opened before the API fixture was advanced; reload to bind the UI to the live skill-plan turn.
  await send("Page.navigate", { url: baseUrl + "/" });
  await new Promise(resolve => setTimeout(resolve, 500));
  const skillButtonSelector = '#actionPanel button[data-combat-kind="Skill"][data-skill-instance="' + chosenCandidate.skillInstanceId + '"][data-skill-plan="' + chosenCandidate.skillOrderPlanId + '"]';
  const boot = await evaluate(`(async () => {
    const deadline = Date.now() + 20000;
    while (Date.now() < deadline) {
      const telemetry = document.querySelector("#telemetryPanel");
      const planRow = [...document.querySelectorAll(".skill-plan-row")].find(row => row.textContent.includes(${JSON.stringify(chosenCandidate.skillOrderPlanId)}));
      const skillButton = document.querySelector(${JSON.stringify(skillButtonSelector)});
      if (telemetry && !telemetry.hidden && planRow && skillButton) {
        return {
          title: document.title,
          telemetryMetrics: document.querySelectorAll(".telemetry-metric").length,
          battlefieldPositions: document.querySelectorAll("#board .cell[data-position-id]").length,
          positionActionButtons: document.querySelectorAll("#actionPanel button[data-prep-position]").length,
          planText: planRow.textContent,
          buttonText: skillButton.textContent,
          buttonPlan: skillButton.dataset.skillPlan,
          buttonInstance: skillButton.dataset.skillInstance,
          reserveSkillSection: [...document.querySelectorAll(".skill-source-label")].some(label => label.textContent.includes("后备武器技能")),
          roleIdentity: [...document.querySelectorAll(".row")].some(row => row.textContent.includes("角色实例"))
        };
      }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { title: document.title, telemetryVisible: !document.querySelector("#telemetryPanel")?.hidden, skillCards: document.querySelectorAll(".skill-instance-card").length, planRows: document.querySelectorAll(".skill-plan-row").length, skillButtons: document.querySelectorAll("#actionPanel button[data-combat-kind=\\"Skill\\"]").length };
  })()`);
  if (!boot.telemetryMetrics || boot.battlefieldPositions !== 6 || !boot.positionActionButtons || !boot.planText || !boot.buttonText || boot.buttonPlan !== chosenCandidate.skillOrderPlanId || boot.buttonInstance !== chosenCandidate.skillInstanceId || !boot.reserveSkillSection || !boot.roleIdentity) throw new Error("Frontend did not render the exact skill plan and full role/current/reserve identity details selected by the Host: " + JSON.stringify({ boot, chosenCandidate }));
  console.log("Browser rendered selected skill plan: " + boot.buttonText + " / " + boot.planText);

  const workspaces = await evaluate(`(() => {
    const click = (name) => {
      const control = [...document.querySelectorAll("#battleWorkspaceNav [data-battle-tab]")].find(node => node.dataset.battleTab === name);
      if (!control) throw new Error("Missing battle workspace tab: " + name);
      control.click();
    };
    const visible = (id) => !document.getElementById(id)?.classList.contains("workspace-panel-hidden");
    const result = {};
    click("telemetry"); result.telemetry = visible("telemetryPanel");
    click("domain"); result.domain = visible("domainPanel");
    click("events"); result.events = visible("timelinePanel");
    click("replay"); result.replay = visible("sessionPanel");
    click("battle"); result.battle = visible("battlePanel");
    result.tabs = document.querySelectorAll("#battleWorkspaceNav [data-battle-tab]").length;
    return result;
  })()`);
  if (workspaces.tabs !== 5 || !workspaces.telemetry || !workspaces.domain || !workspaces.events || !workspaces.replay || !workspaces.battle) {
    throw new Error("Battle visualization workspaces did not switch to their live panels: " + JSON.stringify(workspaces));
  }
  console.log("Browser workspace navigation passed: battle, owner domain, telemetry, event timeline and replay.");

  const boardTarget = await evaluate(`(() => {
    const button = document.querySelector("#board button[data-board-position]");
    if (!button) return null;
    return { positionId: button.dataset.boardPosition, label: button.textContent.trim() };
  })()`);
  if (!boardTarget) throw new Error("Battlefield did not render a directly clickable legal adjacent position.");
  await evaluate(`(() => {
    const button = document.querySelector("#board button[data-board-position]");
    if (!button) throw new Error("Direct battlefield target disappeared.");
    button.click();
    return true;
  })()`);
  const movementPreview = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const step = (state.draft?.steps ?? []).find(item => item.actionId === "prep.swap" && item.targetPositionId === ${JSON.stringify(boardTarget.positionId)});
      if (step && state.planPreview?.accepted) return { targetPositionId: step.targetPositionId, accepted: state.planPreview.accepted };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { targetPositionId: null, accepted: false };
  })()`);
  if (!movementPreview.accepted || movementPreview.targetPositionId !== boardTarget.positionId)
    throw new Error("Clicking a battlefield position did not create an accepted movement/swap preview: " + JSON.stringify({ boardTarget, movementPreview }));
  const movementDraftId = await evaluate("state.draft?.draftId ?? null");
  if (!movementDraftId) throw new Error("Movement preview did not create an Authority draft identity.");
  const cancelledMovement = await postJson("/api/draft", { operation: "Cancel", draftId: movementDraftId });
  if (!cancelledMovement.accepted) throw new Error("Could not cancel the isolated movement preview: " + JSON.stringify(cancelledMovement));
  await send("Page.navigate", { url: baseUrl + "/" });
  const movementReset = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      if (document.querySelector(${JSON.stringify(skillButtonSelector)})) return true;
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return false;
  })()`);
  if (!movementReset) throw new Error("Could not restore the live skill-plan page after cancelling the movement preview.");
  console.log("Direct battlefield interaction passed: " + boardTarget.label + " -> " + boardTarget.positionId);

  const before = await evaluate("state.telemetry.orderActionsDelivered");
  await evaluate(`(() => { const button = document.querySelector(${JSON.stringify(skillButtonSelector)}); if (!button) throw new Error("Exact skill plan action button missing."); button.click(); return true; })()`);
  const draftReady = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const submit = document.querySelector("#submitPlanBtn");
      const selectedStep = (state.draft?.steps ?? []).find(step => step.actionId === "combat.use_skill" && step.skillInstanceId === ${JSON.stringify(chosenCandidate.skillInstanceId)} && step.skillOrderPlanId === ${JSON.stringify(chosenCandidate.skillOrderPlanId)});
      if (selectedStep && state.planPreview?.accepted && submit && !submit.disabled) return { depth: state.draft.depth, accepted: state.planPreview.accepted, submitEnabled: !submit.disabled, skillInstanceId: selectedStep.skillInstanceId, skillOrderPlanId: selectedStep.skillOrderPlanId };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { depth: state.draft?.depth ?? 0, accepted: state.planPreview?.accepted ?? false, submitEnabled: !document.querySelector("#submitPlanBtn")?.disabled };
  })()`);
  if (!draftReady.depth || !draftReady.accepted || !draftReady.submitEnabled) throw new Error("Selecting a visible skill plan did not produce an accepted, submittable Host draft: " + JSON.stringify(draftReady));
  await evaluate(`(() => { document.querySelector("#submitPlanBtn").click(); return true; })()`);

  const result = await evaluate(`(async () => {
    const deadline = Date.now() + 20000;
    while (Date.now() < deadline) {
      const delivered = state.events?.some(event => event.kind === "OrderActionResolved" && event.outcome === "Delivered" && event.skillInstanceId === ${JSON.stringify(chosenCandidate.skillInstanceId)} && event.skillOrderPlanId === ${JSON.stringify(chosenCandidate.skillOrderPlanId)});
      if (delivered && state.telemetry.orderActionsDelivered > ${before}) return { delivered: state.telemetry.orderActionsDelivered, events: state.events.length, revision: state.telemetry.publicRevision };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { delivered: state.telemetry?.orderActionsDelivered ?? 0, events: state.events?.length ?? 0, revision: state.telemetry?.publicRevision ?? -1 };
  })()`);
  if (!(result.delivered > before)) throw new Error("Clicking the skill plan did not produce a Delivered order and telemetry increment: " + JSON.stringify({ before, result }));
  console.log("Browser E2E passed: visible skill plan selected, preview accepted, submitted, and Delivered effect observed; telemetry=" + result.delivered + ", revision=" + result.revision);
} finally {
  socket.close();
}
