import { createHash } from "node:crypto";

const baseUrl = process.env.ATBDUEL_HOST_URL || "http://127.0.0.1:5188";
const debugUrl = "http://127.0.0.1:9224/json/list";
console.log("Host browser smoke starting: " + baseUrl);

const [pageResponse, buildResponse] = await Promise.all([
  fetch(baseUrl + "/"),
  fetch(baseUrl + "/api/build", { cache: "no-store" })
]);
if (!pageResponse.ok || !buildResponse.ok) throw new Error("Host did not expose its page and runtime identity endpoint.");
const pageHtml = await pageResponse.text();
const buildIdentity = await buildResponse.json();
const assetVersion = pageHtml.match(/app[.]js[?]v=([a-f0-9]{64})/);
if (!assetVersion) throw new Error("Served index.html does not reference a content-addressed app.js asset.");
if (assetVersion[1] !== buildIdentity.appModulesSha256) throw new Error("HTML cache key does not match Host JavaScript module bundle SHA-256.");
const cssVersion = pageHtml.match(/styles[.]css[?]v=([a-f0-9]{64})/);
if (!cssVersion || cssVersion[1] !== buildIdentity.stylesCssSha256) throw new Error("HTML cache key does not match Host styles.css SHA-256.");
const cssResponse = await fetch(baseUrl + "/styles.css?v=" + buildIdentity.stylesCssSha256, { cache: "no-store" });
if (!cssResponse.ok) throw new Error("Content-addressed styles.css returned HTTP " + cssResponse.status);
const fetchedCssBytes = Buffer.from(await cssResponse.arrayBuffer());
const fetchedCssHash = createHash("sha256").update(fetchedCssBytes).digest("hex");
const cssSource = fetchedCssBytes.toString("utf8");
if (fetchedCssHash !== buildIdentity.stylesCssSha256) throw new Error("Fetched styles.css bytes do not match the Host-reported SHA-256.");
const cssOutsideTokens = cssSource.replace(/:root\s*\{[\s\S]*?\}/, "");
if (/#(?:[0-9a-f]{3,8})\b|rgba?\(/i.test(cssOutsideTokens)) {
  throw new Error("A stylesheet color bypasses the shared warm CSS token palette.");
}
if (/linear-gradient|radial-gradient|#12151d|#1c2230/i.test(cssSource) ||
    !/button,\s*\.btn\s*\{[^}]*min-height:\s*32px/s.test(cssSource)) {
  throw new Error("The stylesheet violates the warm, low-density, accessible control contract.");
}
const spacingTokens = ["--space-1: 8px", "--space-2: 16px", "--space-3: 24px"];
if (!spacingTokens.every(token => cssSource.includes(token)) ||
    !/\.layout\s*\{[^}]*flex-direction:\s*column/s.test(cssSource) ||
    !/\.prep-grid\s*\{[^}]*flex-direction:\s*column/s.test(cssSource)) {
  throw new Error("The main workspaces no longer follow the 8pt spacing grid and single-column narrative layout.");
}
const fontSizes = [...new Set([...cssSource.matchAll(/font-size:\s*(\d+px)/g)].map(match => match[1]))].sort();
if (fontSizes.join(",") !== "12px,14px,20px") {
  throw new Error("Typography must use exactly the three approved sizes (12/14/20px): " + fontSizes.join(", "));
}
if (!/\.ontology-card\s*\{[^}]*padding:\s*20px/s.test(cssSource)) {
  throw new Error("State/cause cards must preserve the minimum 20px internal spacing.");
}
const assetResponse = await fetch(baseUrl + "/app.js?v=" + buildIdentity.appJsSha256, { cache: "no-store" });
if (!assetResponse.ok) throw new Error("Content-addressed app.js returned HTTP " + assetResponse.status);
const fetchedAssetBytes = Buffer.from(await assetResponse.arrayBuffer());
const fetchedAssetHash = createHash("sha256").update(fetchedAssetBytes).digest("hex");
if (fetchedAssetHash !== buildIdentity.appJsSha256) throw new Error("Fetched app.js bytes do not match the Host-reported SHA-256.");
const appSourceForStructure = fetchedAssetBytes.toString("utf8");
if (/UNIT_NAMES|OUTCOME_LABELS|Old-style battle rendering|cellsPerSide|classicView|legacyMode/.test(appSourceForStructure)) {
  throw new Error("Frontend still contains fixed legacy identity, symmetry, renderer or compatibility branches.");
}
const [battleModuleResponse, battleBoardResponse, domainModuleResponse, domainResourcesResponse] = await Promise.all([
  fetch(baseUrl + "/js/features/battle.js", { cache: "no-store" }),
  fetch(baseUrl + "/js/features/battle-board.js", { cache: "no-store" }),
  fetch(baseUrl + "/js/features/domain.js", { cache: "no-store" }),
  fetch(baseUrl + "/js/features/domain-resources.js", { cache: "no-store" })
]);
if (!battleModuleResponse.ok || !battleBoardResponse.ok || !domainModuleResponse.ok || !domainResourcesResponse.ok) {
  throw new Error("Extracted battle/domain feature modules are not served by the Host.");
}
const battleModuleSource = await battleModuleResponse.text();
const battleBoardModuleSource = await battleBoardResponse.text();
const domainModuleSource = await domainModuleResponse.text();
const domainResourcesModuleSource = await domainResourcesResponse.text();
if (!battleBoardModuleSource.includes("view?.battle?.phase")) {
  throw new Error("Battle phase labels must fall back to the phase node id supplied by the Host projection.");
}
if (!battleModuleSource.includes("createBattleBoardFeature") || !battleModuleSource.includes("createBattlePreviewFeature")) {
  throw new Error("Battle feature must compose its extracted board, telemetry and preview sub-projections.");
}
if (!domainModuleSource.includes("createDomainEventsFeature") || !domainModuleSource.includes("createDomainResourcesFeature")) {
  throw new Error("Domain feature must compose its extracted event and resource sub-projections.");
}
console.log("Runtime identity verified: build=" + buildIdentity.buildId + ", host=" + buildIdentity.hostAssemblySha256 + ", app.js=" + fetchedAssetHash + ", styles.css=" + fetchedCssHash);

// WEB-02: new target-mode semantics must come from the real Host catalogue projection,
// not from a JavaScript reimplementation. Verify the migrated content definitions.
const metaResponse = await fetch(baseUrl + "/api/meta", { cache: "no-store" });
if (!metaResponse.ok) throw new Error("Host did not expose /api/meta for target-mode verification.");
const meta = await metaResponse.json();
const catalogSkills = meta?.catalog?.skills ?? [];
const catalogWeapons = meta?.catalog?.weapons ?? [];
const meteor = catalogSkills.find(skill => skill.id === "sk_sig_c08");
const ray = catalogSkills.find(skill => skill.id === "sk_sig_c03");
const groupHeal = catalogSkills.find(skill => skill.id === "sk_role_hidden");
const bow = catalogWeapons.find(weapon => weapon.id === "w17");
if (!meteor?.powerTiers?.every(tier => tier.centerAnchored === true && tier.affected === "Both" && tier.requiresOccupant === false)) {
  throw new Error("Host catalogue lost sk_sig_c08 friendly-fire empty-cell center pattern.");
}
if (!ray?.powerTiers?.every(tier => tier.centerAnchored === true && tier.blocker === "FirstUnit")) {
  throw new Error("Host catalogue lost sk_sig_c03 FirstUnit ray pattern.");
}
if (!groupHeal?.powerTiers?.every(tier => tier.centerAnchored === true && tier.affected === "Ally" && tier.patternWidth === 3)) {
  throw new Error("Host catalogue lost sk_role_hidden three-cell ally heal pattern.");
}
if (!bow || bow.centerAnchored !== true || bow.patternWidth <= 1 || bow.blocker !== "None") {
  throw new Error("Host catalogue lost w17 center-anchored group bow pattern.");
}
console.log("Host catalogue target-mode projection verified: meteor/ray/heal/bow.");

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

 // W5/W6: owner-private weapon identity must not enter public projections.
 // Viewer event sequences are independently contiguous; hidden events create no gaps.
 const publicUnits = hostState.view?.battle?.units ?? [];
 const ownUnitIds = new Set((hostState.view?.ownUnits ?? []).map(unit => unit.unitId));
 if (!publicUnits.some(unit => !ownUnitIds.has(unit.unitId) && unit.hasHiddenReserve === true)) throw new Error("Privacy smoke fixture does not expose an opponent hidden-reserve case.");
 for (const unit of publicUnits) {
   if (ownUnitIds.has(unit.unitId)) continue;
   for (const privateField of ["reserveWeaponId", "reserveWeaponInstanceId", "reserveWeaponSkills", "reserveWeaponSkillSlots"]) {
     if (Object.prototype.hasOwnProperty.call(unit, privateField)) {
       throw new Error("Opponent/public projection leaked " + privateField + " for unit " + unit.unitId);
     }
   }
 }
 const viewerEvents = hostState.events ?? [];
 const viewerSequences = viewerEvents.map(event => event.sequence);
 for (let index = 1; index < viewerSequences.length; index++) {
   if (viewerSequences[index] !== viewerSequences[index - 1] + 1) {
     throw new Error("Viewer event stream contains a sequence gap: " + viewerSequences[index - 1] + " -> " + viewerSequences[index]);
   }
 }
 const visibleSequences = new Set(viewerSequences);
 for (const event of viewerEvents) {
   if (event.causeSequence != null && !visibleSequences.has(event.causeSequence)) {
     throw new Error("Causal link points outside the viewer event stream: " + event.causeSequence);
   }
 }
 console.log("Viewer privacy and causality verified: " + publicUnits.length + " public units, " + viewerEvents.length + " contiguous viewer events.");
const resourceVisualStart = domainResourcesModuleSource.indexOf("const RESOURCE_SHAPE_VISUALS");
const resourceVisualEnd = domainResourcesModuleSource.indexOf("function resourceLiquidClass", resourceVisualStart);
const resourceVisualSource = domainResourcesModuleSource.slice(resourceVisualStart, resourceVisualEnd);
if (resourceVisualStart < 0 || resourceVisualEnd < 0 ||
    !resourceVisualSource.includes('color: "var(--accent)"') ||
    !resourceVisualSource.includes('color: "var(--muted)"') ||
    /#(?:[0-9a-f]{3,8})\b/i.test(resourceVisualSource)) {
  throw new Error("Resource shape markers escaped the single warm accent/muted CSS token palette.");
}
console.log("Warm visual contract verified: stylesheet colors are tokenized, element markers use one accent, gradients/cold backgrounds are absent, and controls are at least 32px.");
const expectedResourceReadouts = (hostState.view?.ownUnits ?? [])
  .flatMap(unit => unit.domain?.readouts ?? [])
  .filter(readout => readout.expectedResource != null);
if (!expectedResourceReadouts.length) {
  throw new Error("Fixture exposes no owner-private expected-resource readouts to verify in the browser.");
}
const ownerFacts = (hostState.view?.ownUnits ?? []).flatMap(unit => unit.domain?.stateFacts ?? []);
if (!ownerFacts.length) throw new Error("Owner projection contains no state facts for the explicit fact/source contract.");
if (!ownerFacts.some(fact => fact.visibility === "OwnerPrivate") ||
    !ownerFacts.some(fact => fact.visibility === "Public")) {
  throw new Error("Owner projection must distinguish both owner-private and public state facts: " + JSON.stringify([...new Set(ownerFacts.map(fact => fact.visibility))]));
}
if (process.env.ATBDUEL_HOST_HOTSEAT !== "1" &&
    !ownerFacts.some(fact => fact.causeSequence != null) &&
    !(hostState.view?.ownUnits ?? []).some(unit => (unit.domain?.domainEvents ?? []).some(event => event.causeSequence != null))) {
  throw new Error("State facts/domain events contain no causal references for the explicit cause-link contract.");
}
const ownerEventSequenceSet = new Set(viewerEvents.map(event => event.sequence));
for (const fact of ownerFacts) {
  for (const field of ["subject", "kind", "visibility", "source", "reason"]) {
    if (fact[field] == null || fact[field] === "") throw new Error("Projected state fact is missing " + field + ": " + JSON.stringify(fact));
  }
  if (!Number.isInteger(fact.revision) || !Number.isInteger(fact.tick)) {
    throw new Error("Projected state fact is missing integer revision/tick coordinates: " + JSON.stringify(fact));
  }
  if (fact.visibility !== "OwnerPrivate" && fact.visibility !== "Public") {
    throw new Error("Projected state fact has an unknown visibility label: " + JSON.stringify(fact));
  }
  if (fact.causeSequence != null && !ownerEventSequenceSet.has(fact.causeSequence)) {
    throw new Error("State fact causal reference is not visible in the same viewer event stream: " + fact.causeSequence);
  }
}
for (const unit of publicUnits) {
  if (Object.prototype.hasOwnProperty.call(unit, "domain") || Object.prototype.hasOwnProperty.call(unit, "stateFacts")) {
    throw new Error("Owner-domain facts leaked into the public battle unit projection.");
  }
}
console.log("State-fact contract verified: " + ownerFacts.length + " owner/public facts retain visibility, source, reason, revision, tick and viewer-scoped causality.");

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
if (!chosenCandidate.skillInstanceId || !chosenCandidate.skillOrderInstanceId) throw new Error("Skill candidate is missing skill instance or order plan identity.");
console.log("Host API prepared a live skill-plan turn: " + chosenCandidate.skillInstanceId + " / " + chosenCandidate.skillOrderInstanceId);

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
    const timer = setTimeout(() => { pending.delete(id); reject(new Error("DevTools timed out: " + method)); }, 90000);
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
  let skillButtonSelector = '#actionPanel button[data-combat-kind="Skill"][data-skill-instance="' + chosenCandidate.skillInstanceId + '"][data-skill-plan="' + chosenCandidate.skillOrderInstanceId + '"]';
  const boot = await evaluate(`(async () => {
    const deadline = Date.now() + 20000;
    while (Date.now() < deadline) {
      const telemetry = document.querySelector("#telemetryPanel");
      const planRow = [...document.querySelectorAll(".skill-plan-row")].find(row => row.textContent.includes(${JSON.stringify(chosenCandidate.skillOrderInstanceId)}));
      const skillButton = document.querySelector(${JSON.stringify(skillButtonSelector)});
      if (telemetry && !telemetry.hidden && planRow && skillButton) {
        return {
          title: document.title,
          buildIdentity: document.querySelector("#buildIdentityPill")?.textContent ?? "",
          runtimeBuildId: document.documentElement.dataset.hostBuildId ?? "",
          runtimeAppJsSha256: document.documentElement.dataset.appJsSha256 ?? "",
          telemetryMetrics: document.querySelectorAll(".telemetry-metric").length,
          battlefieldPositions: document.querySelectorAll("#board .cell[data-position-id]").length,
          positionActionButtons: document.querySelectorAll("#actionPanel button[data-prep-position]").length,
          planText: planRow.textContent,
          buttonText: skillButton.textContent,
          buttonPlan: skillButton.dataset.skillPlan,
          buttonInstance: skillButton.dataset.skillInstance,
          reserveSkillSection: [...document.querySelectorAll(".skill-source-label")].some(label => label.textContent.includes("备用武器技能")),
          roleIdentity: [...document.querySelectorAll(".row")].some(row => row.textContent.includes("角色实例")),
          contributionRows: document.querySelectorAll(".attack-contribution .contribution-row").length,
          targetingExplanationPresent: Boolean(window.__ATB_TEST_HOOKS__.state.targetingExplanation),
          targetingNoteRows: document.querySelectorAll(".targeting-note").length,
          hitTimelineRows: document.querySelectorAll(".hit-timeline ol li").length,
          settlementDetails: document.querySelectorAll(".settlement-detail").length
        };
      }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { title: document.title, telemetryVisible: !document.querySelector("#telemetryPanel")?.hidden, skillCards: document.querySelectorAll(".skill-instance-card").length, planRows: document.querySelectorAll(".skill-plan-row").length, skillButtons: document.querySelectorAll("#actionPanel button[data-combat-kind=\\"Skill\\"]").length };
  })()`);
  if (!boot.buildIdentity.includes(String(buildIdentity.buildId ?? "untracked").slice(0, 12)) || boot.runtimeBuildId !== (buildIdentity.buildId ?? "untracked") || boot.runtimeAppJsSha256 !== buildIdentity.appJsSha256) throw new Error("Visible page build identity does not match the Host API identity: " + JSON.stringify(boot));
  if (!boot.telemetryMetrics || boot.battlefieldPositions !== 6 || !boot.positionActionButtons || !boot.planText || !boot.buttonText || boot.buttonPlan !== chosenCandidate.skillOrderInstanceId || boot.buttonInstance !== chosenCandidate.skillInstanceId || !boot.reserveSkillSection || !boot.roleIdentity) throw new Error("Frontend did not render the exact skill plan and full role/current/reserve identity details selected by the Host: " + JSON.stringify({ boot, chosenCandidate }));
  if (boot.contributionRows < 4) throw new Error("Attack contribution breakdown was not rendered: " + JSON.stringify(boot));
  if (boot.targetingExplanationPresent && boot.targetingNoteRows !== 1) throw new Error("Authoritative targeting explanation was not rendered: " + JSON.stringify(boot));
  console.log("Browser rendered selected skill plan: " + boot.buttonText + " / " + boot.planText);

  const extensionFallback = await evaluate(`(async () => {
    const originalBaseContext = window.__ATB_TEST_HOOKS__.battleUi.baseContext;
    const originalRevision = window.__ATB_TEST_HOOKS__.state.view.battle.revision;
    window.__ATB_TEST_HOOKS__.battleUi.baseContext = null;
    window.__ATB_TEST_HOOKS__.state.availableActions = [...(window.__ATB_TEST_HOOKS__.state.availableActions ?? []), { actionId: "custom.future-action" }];
    window.__ATB_TEST_HOOKS__.renderActionPanel();
    const extensionButton = [...document.querySelectorAll("#actionPanel button[data-extension-action]")]
      .find(button => button.textContent.includes("custom.future-action"));
    if (!extensionButton) throw new Error("An unrecognized Authority action id was not rendered as a raw extension candidate.");
    extensionButton.click();
    const deadline = Date.now() + 10000;
    while (Date.now() < deadline &&
        (window.__ATB_TEST_HOOKS__.busy || (window.__ATB_TEST_HOOKS__.state.availableActions ?? []).some(candidate => candidate.actionId === "custom.future-action"))) {
      await new Promise(resolve => setTimeout(resolve, 50));
    }
    const result = {
      beforeRevision: originalRevision,
      afterRevision: window.__ATB_TEST_HOOKS__.state.view.battle.revision,
      notice: document.querySelector("#notice")?.textContent ?? "",
      candidateStillInjected: (window.__ATB_TEST_HOOKS__.state.availableActions ?? []).some(candidate => candidate.actionId === "custom.future-action")
    };
    window.__ATB_TEST_HOOKS__.battleUi.baseContext = originalBaseContext;
    window.__ATB_TEST_HOOKS__.renderActionPanel();
    return result;
  })()`);
  if (extensionFallback.beforeRevision !== extensionFallback.afterRevision ||
      extensionFallback.candidateStillInjected ||
      !extensionFallback.notice.includes("UnknownAction")) {
    throw new Error("Unknown action fallback did not render and forward the raw id to Authority without mutating battle state: " + JSON.stringify(extensionFallback));
  }
  console.log("Unknown action fallback verified: custom.future-action rendered verbatim, forwarded to Authority, rejected as UnknownAction, and left battle revision unchanged.");

  const expectedDomainCauseLinks = (hostState.view?.ownUnits ?? []).reduce((sum, unit) =>
    sum + (unit.domain?.stateFacts ?? []).filter(fact => fact.causeSequence != null).length
        + (unit.domain?.domainEvents ?? []).filter(event => event.causeSequence != null).length, 0);
  const recentEventSequences = new Set((hostState.events ?? []).slice(-200).map(event => event.sequence));
  const causeSequenceForNavigation = (hostState.view?.ownUnits ?? [])
    .flatMap(unit => [
      ...(unit.domain?.stateFacts ?? []).map(fact => fact.causeSequence),
      ...(unit.domain?.domainEvents ?? []).map(event => event.causeSequence)
    ])
    .find(sequence => sequence != null && recentEventSequences.has(sequence));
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
    result.expectedResourceCount = document.querySelectorAll("#domainPanel .expected-resource-disclosure").length;
    result.expectedResourceLabels = [...document.querySelectorAll("#domainPanel .expected-resource-disclosure summary")]
      .map(node => node.textContent);
    result.factDetailsVisible = document.querySelector("#domainPanel").textContent.includes("状态与因果")
      && document.querySelector("#domainPanel").textContent.includes("状态事实")
      && document.querySelector("#domainPanel").textContent.includes("实体与能力来源")
      && document.querySelector("#domainPanel").textContent.includes("领域事件")
      && document.querySelector("#domainPanel").textContent.includes("来源")
      && document.querySelector("#domainPanel").textContent.includes("原因")
      && document.querySelector("#domainPanel").textContent.includes("rev")
      && document.querySelector("#domainPanel").textContent.includes("tick");
    const expectedCauseLinks = ${expectedDomainCauseLinks};
    const causeLinks = [...document.querySelectorAll("#domainPanel .cause-link[data-cause-sequence]")];
    result.causalLinkCount = causeLinks.length;
    if (causeLinks.length < expectedCauseLinks) {
      throw new Error("State facts/domain events do not expose clickable causal links: expected " + expectedCauseLinks + ", rendered " + causeLinks.length);
    }
    const navigationSequence = ${JSON.stringify(causeSequenceForNavigation)};
    if (navigationSequence != null) {
      const link = causeLinks.find(item => Number(item.dataset.causeSequence) === navigationSequence);
      if (!link) throw new Error("The recent source event has no corresponding causal link: " + navigationSequence);
      link.click();
      const target = document.getElementById("event-" + navigationSequence);
      if (!target || !target.classList.contains("flash")) {
        throw new Error("A state-fact/domain-event causal link did not focus its source event row: " + navigationSequence);
      }
      result.causalNavigation = true;
    } else {
      result.causalNavigation = expectedCauseLinks === 0;
    }
    click("events"); result.events = visible("timelinePanel");
    click("replay"); result.replay = visible("sessionPanel");
    click("battle"); result.battle = visible("battlePanel");
    result.tabs = document.querySelectorAll("#battleWorkspaceNav [data-battle-tab]").length;
    return result;
  })()`);
  if (workspaces.expectedResourceCount !== expectedResourceReadouts.length ||
      !workspaces.expectedResourceLabels.every(label => label.includes("订单 #") && label.includes("资源预测"))) {
    throw new Error("Owner order readouts are not rendered with their matching expected-resource forecasts: " + JSON.stringify(workspaces));
  }
  if (workspaces.tabs !== 5 || !workspaces.telemetry || !workspaces.domain || !workspaces.factDetailsVisible || !workspaces.events || !workspaces.replay || !workspaces.battle || !workspaces.causalNavigation) {
    throw new Error("Battle visualization workspaces did not switch to their live panels: " + JSON.stringify(workspaces));
  }
  console.log("Browser workspace navigation passed: battle, owner domain, telemetry, event timeline and replay.");

  const timeline = await evaluate(`(() => {
    const search = document.getElementById("eventSearch");
    const category = document.getElementById("eventCategoryFilter");
    const follow = document.getElementById("eventFollowLatest");
    const log = document.getElementById("eventLog");
    if (!search || !category || !follow || !log) throw new Error("Event timeline controls are incomplete.");
    const initialRows = [...log.querySelectorAll(".event-item")];
    if (!initialRows.length) throw new Error("The deterministic battle fixture produced no visible timeline events.");
    const firstLabel = initialRows[0].querySelector(".event-kind")?.textContent ?? "";
    search.value = firstLabel;
    search.dispatchEvent(new Event("input", { bubbles: true }));
    const searchRows = [...log.querySelectorAll(".event-item")];
    if (!searchRows.length || searchRows.some(row => !row.textContent.includes(firstLabel))) {
      throw new Error("Timeline search did not restrict events to the entered keyword.");
    }
    search.value = "__atb_no_such_event__";
    search.dispatchEvent(new Event("input", { bubbles: true }));
    const noMatchMessage = log.textContent.includes("没有符合当前条件");
    if (log.querySelectorAll(".event-item").length !== 0 || !noMatchMessage) {
      throw new Error("Timeline search did not present a useful empty state.");
    }
    search.value = "";
    search.dispatchEvent(new Event("input", { bubbles: true }));
    const firstCategory = log.querySelector(".event-item")?.dataset.eventCategory;
    if (!firstCategory) throw new Error("Timeline rows are missing their presentation category.");
    category.value = firstCategory;
    category.dispatchEvent(new Event("change", { bubbles: true }));
    const categoryRows = [...log.querySelectorAll(".event-item")];
    if (!categoryRows.length || categoryRows.some(row => row.dataset.eventCategory !== firstCategory)) {
      throw new Error("Timeline category filter returned events outside the selected category.");
    }
    follow.checked = false;
    follow.dispatchEvent(new Event("change", { bubbles: true }));
    const followCanPause = !follow.checked;
    follow.checked = true;
    follow.dispatchEvent(new Event("change", { bubbles: true }));
    category.value = "all";
    category.dispatchEvent(new Event("change", { bubbles: true }));
    return {
      initialCount: initialRows.length,
      searchCount: searchRows.length,
      noMatchMessage,
      category: firstCategory,
      categoryCount: categoryRows.length,
      followCanPause,
      accessibleRegion: log.getAttribute("aria-label")
    };
  })()`);
  if (!timeline.noMatchMessage || !timeline.followCanPause ||
      timeline.accessibleRegion !== "战斗事件时间线" || timeline.categoryCount < 1) {
    throw new Error("Event timeline search/filter/follow controls failed browser verification: " + JSON.stringify(timeline));
  }
  console.log("Event timeline interactions passed: keyword search, empty state, category filter and follow-latest toggle.");

  if (causeSequenceForNavigation != null) {
    const causalFilterRecovery = await evaluate(`(() => {
      const search = document.getElementById("eventSearch");
      const category = document.getElementById("eventCategoryFilter");
      const click = (name) => [...document.querySelectorAll("#battleWorkspaceNav [data-battle-tab]")].find(node => node.dataset.battleTab === name)?.click();
      search.value = "__filtered_before_cause_navigation__";
      search.dispatchEvent(new Event("input", { bubbles: true }));
      category.value = "combat";
      category.dispatchEvent(new Event("change", { bubbles: true }));
      click("domain");
      const link = [...document.querySelectorAll("#domainPanel .cause-link")].find(item => Number(item.dataset.causeSequence) === ${JSON.stringify(causeSequenceForNavigation)});
      if (!link) throw new Error("Expected causal link was not present in owner facts.");
      link.click();
      const target = document.getElementById("event-" + ${JSON.stringify(causeSequenceForNavigation)});
      return {
        targetVisible: Boolean(target),
        targetFocused: document.activeElement === target,
        searchCleared: search.value === "",
        categoryReset: category.value === "all",
        targetHighlighted: target?.classList.contains("flash") ?? false
      };
    })()`);
    if (!causalFilterRecovery.targetVisible || !causalFilterRecovery.targetFocused ||
        !causalFilterRecovery.searchCleared || !causalFilterRecovery.categoryReset ||
        !causalFilterRecovery.targetHighlighted) {
      throw new Error("Causal navigation did not reveal a source event hidden by timeline filters: " + JSON.stringify(causalFilterRecovery));
    }
    console.log("Causal navigation recovered filtered source event: " + JSON.stringify(causalFilterRecovery));
  }



  const spectatorResponse = await fetch(baseUrl + "/api/state?viewer=Spectator", { cache: "no-store" });
  if (!spectatorResponse.ok) throw new Error("Spectator state endpoint returned HTTP " + spectatorResponse.status + ": " + await spectatorResponse.text());
  const spectatorState = await spectatorResponse.json();
  const spectatorEvents = spectatorState.events ?? [];
  if (spectatorState.view?.viewer !== "Spectator" ||
      (spectatorState.view?.ownUnits ?? []).length !== 0 ||
      spectatorState.characterCollection != null ||
      (spectatorState.availableActions ?? []).length !== 0 ||
      spectatorState.awaitingHuman ||
      spectatorState.telemetry?.viewer !== "Spectator" ||
      (spectatorState.view?.battle?.units ?? []).length !== publicUnits.length) {
    throw new Error("Spectator projection contains owner-only data or actionable controls: " + JSON.stringify({
      viewer: spectatorState.view?.viewer,
      ownUnits: spectatorState.view?.ownUnits?.length,
      characterCollection: spectatorState.characterCollection,
      actions: spectatorState.availableActions,
      awaitingHuman: spectatorState.awaitingHuman,
      telemetryViewer: spectatorState.telemetry?.viewer
    }));
  }
  for (let index = 0; index < spectatorEvents.length; index++) {
    if (spectatorEvents[index].sequence !== index + 1) throw new Error("Spectator event sequence contains a privacy-revealing gap.");
  }
  if (spectatorState.telemetry?.publicRevision !== hostState.telemetry?.publicRevision) {
    throw new Error("Read-only spectator projection changed the public revision.");
  }
  console.log("Spectator projection verified: public units/events only, no owner collection or action candidates, contiguous public sequence, unchanged public revision.");

  const spectatorUi = await evaluate(`(async () => {
    const button = document.querySelector("#togglePublicViewBtn");
    if (!button || button.hidden) throw new Error("Public spectator view toggle is missing from the active battle header.");
    let deadline = Date.now() + 5000;
    while (Date.now() < deadline && button.disabled) {
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    if (button.disabled) throw new Error("Public spectator view toggle stayed disabled while the previous action was settling.");
    button.click();
    deadline = Date.now() + 5000;
    while (Date.now() < deadline && !document.querySelector("#viewerPill")?.textContent.includes("公开观战")) {
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    const battleTab = [...document.querySelectorAll("#battleWorkspaceNav [data-battle-tab]")].find(node => node.dataset.battleTab === "battle");
    battleTab?.click();
    await new Promise(resolve => setTimeout(resolve, 150));
    const publicViewer = document.querySelector("#viewerPill")?.textContent ?? "";
    const publicPanelText = document.querySelector("#actionPanel")?.textContent ?? "";
    const publicReadOnly = document.querySelector("#newGameBtn")?.disabled === true
      && document.querySelector("#autoTickBtn")?.disabled === true
      && [...document.querySelectorAll("#actionPanel button")].every(node => node.disabled)
      && publicPanelText.includes("公开观战视角为只读")
      && !document.querySelector("#actionPanel [data-action-id]");
    const publicBoardVisible = document.querySelectorAll("#board .unit-card").length > 0;
    if (!publicViewer.includes("公开观战") || !publicReadOnly || !publicBoardVisible) {
      throw new Error("Spectator UI did not become a visible read-only public battle: " + JSON.stringify({ publicViewer, publicReadOnly, publicBoardVisible, newGameDisabled: document.querySelector("#newGameBtn")?.disabled, autoTickDisabled: document.querySelector("#autoTickBtn")?.disabled, importDisabled: document.querySelector("#importReplayBtn")?.disabled, boardText: document.querySelector("#board")?.textContent?.slice(0, 500), panelText: document.querySelector("#actionPanel")?.textContent?.slice(0, 300) }));
    }
    button.click();
    deadline = Date.now() + 5000;
    while (Date.now() < deadline && !document.querySelector("#viewerPill")?.textContent.includes("玩家")) {
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    const seatViewer = document.querySelector("#viewerPill")?.textContent ?? "";
    if (!seatViewer.includes("玩家") || document.querySelector("#newGameBtn")?.disabled) {
      throw new Error("Returning from spectator mode did not restore the active seat view: " + seatViewer);
    }
    return { publicViewer, seatViewer, publicReadOnly, publicBoardVisible };
  })()`);
  console.log("Spectator UI toggle passed: " + JSON.stringify(spectatorUi));


  const replayResponse = await fetch(baseUrl + "/api/replay", { cache: "no-store" });
  if (!replayResponse.ok) throw new Error("Read-only replay endpoint returned HTTP " + replayResponse.status + ": " + await replayResponse.text());
  const replayExport = await replayResponse.json();
  if (replayExport.format !== "atb-duel.readonly-replay.v1" || replayExport.readOnly !== true ||
      !replayExport.replay?.initialView || !replayExport.replay?.finalView || !Array.isArray(replayExport.replay?.events)) {
    throw new Error("Read-only replay endpoint returned an incomplete or importable document: " + JSON.stringify(replayExport));
  }
  if (!replayExport.context?.configurationDigest ||
      !replayExport.context.phaseTrace?.length ||
      !Array.isArray(replayExport.context.preparationTrace) ||
      !replayExport.context?.concepts?.signatures?.phaseGraph ||
      !replayExport.context.phaseGraphId ||
      !replayExport.context.phaseNodes?.length ||
      !replayExport.context.preparationProtocolId ||
      !replayExport.context.preparationNodes?.length ||
      !replayExport.context.conceptCatalog?.every(item => item.capabilities?.length)) {
    throw new Error("Read-only replay context is missing concept signatures, phase graph or preparation protocol declarations.");
  }
  console.log("Read-only replay API verified: " + replayExport.replay.events.length + " viewer-visible events.");

  const replayUi = await evaluate(`(async () => {
    const openButton = document.querySelector("#openReadOnlyReplayBtn");
    const exportButton = document.querySelector("#exportReadOnlyReplayBtn");
    const dialog = document.querySelector("#replayDialog");
    if (!openButton || !exportButton || !dialog || openButton.disabled || exportButton.disabled) {
      throw new Error("Read-only replay controls are missing or disabled after battle start.");
    }
    const revisionBefore = window.__ATB_TEST_HOOKS__.state.telemetry?.publicRevision ?? null;
    openButton.click();
    const deadline = Date.now() + 8000;
    while (Date.now() < deadline && !dialog.open) await new Promise(resolve => setTimeout(resolve, 50));
    if (!dialog.open) throw new Error("The read-only replay dialog did not open.");
    const rendered = {
      title: document.querySelector("#replayDialogTitle")?.textContent ?? "",
      metadata: document.querySelector("#replayMeta")?.textContent ?? "",
      sections: document.querySelectorAll("#replayBody .replay-section").length,
      hasReplayContext: Boolean(document.querySelector("#replayBody .replay-context")),
      eventRows: document.querySelectorAll("#replayBody .event").length,
      warning: document.querySelector("#replayBody .replay-warning")?.textContent ?? ""
    };
    document.querySelector("#closeReplayDialogBtn").click();
    const originalCreateObjectURL = URL.createObjectURL;
    const originalAnchorClick = HTMLAnchorElement.prototype.click;
    window.__readonlyReplayDownload = null;
    URL.createObjectURL = blob => {
      window.__readonlyReplayDownload = blob.text().then(text => JSON.parse(text));
      return "blob:readonly-replay-e2e";
    };
    HTMLAnchorElement.prototype.click = function() {
      if (this.download?.startsWith("atb-duel-readonly-replay-seed-")) {
        window.__readonlyReplayFilename = this.download;
        return;
      }
      return originalAnchorClick.call(this);
    };
    try {
      exportButton.click();
      const exportDeadline = Date.now() + 8000;
      while (Date.now() < exportDeadline && !window.__readonlyReplayDownload) await new Promise(resolve => setTimeout(resolve, 50));
      if (!window.__readonlyReplayDownload) throw new Error("Clicking the read-only export button did not create a JSON download.");
      const documentValue = await window.__readonlyReplayDownload;
      return {
        ...rendered,
        filename: window.__readonlyReplayFilename ?? "",
        format: documentValue.format,
        readOnly: documentValue.readOnly,
        hasInitialView: Boolean(documentValue.replay?.initialView),
        hasFinalView: Boolean(documentValue.replay?.finalView),
        eventCount: documentValue.replay?.events?.length ?? -1,
        revisionBefore,
        revisionAfter: window.__ATB_TEST_HOOKS__.state.telemetry?.publicRevision ?? null
      };
    } finally {
      URL.createObjectURL = originalCreateObjectURL;
      HTMLAnchorElement.prototype.click = originalAnchorClick;
    }
  })()`);
  if (replayUi.title !== "只读回放快照" || !replayUi.metadata.includes("只读") ||
      replayUi.sections < 3 || !replayUi.hasReplayContext || !replayUi.warning.includes("不提供导入") ||
      !replayUi.filename.startsWith("atb-duel-readonly-replay-seed-") ||
      replayUi.format !== "atb-duel.readonly-replay.v1" || replayUi.readOnly !== true ||
      !replayUi.hasInitialView || !replayUi.hasFinalView || replayUi.eventCount < 0 ||
      replayUi.revisionBefore == null || replayUi.revisionBefore !== replayUi.revisionAfter) {
    throw new Error("Read-only replay UI/export did not render a stable, non-mutating snapshot: " + JSON.stringify(replayUi));
  }
  console.log("Read-only replay UI and JSON download passed without changing the live battle revision.");

  const boardTarget = await evaluate(`(() => {
    const positions = window.__ATB_TEST_HOOKS__.state.view?.battle?.positions ?? [];
    const buttons = [...document.querySelectorAll("#board button[data-board-position]")];
    const targetPosition = positions.find(position =>
      (position.occupantUnitId ?? null) === null &&
      buttons.some(button => button.dataset.boardPosition === position.id))
      ?? positions.find(position => buttons.some(button => button.dataset.boardPosition === position.id));
    if (!targetPosition) return null;
    const button = buttons.find(item => item.dataset.boardPosition === targetPosition.id);
    const pendingUnitId = window.__ATB_TEST_HOOKS__.state.view?.battle?.pendingUnitId;
    const actor = (window.__ATB_TEST_HOOKS__.state.view?.ownUnits ?? []).find(unit => unit.unitId === pendingUnitId);
    const origin = positions.find(position => position.occupantUnitId === pendingUnitId);
    if (!actor || !origin) return null;
    return {
      positionId: targetPosition.id,
      label: button.textContent.trim(),
      pendingUnitId,
      originPositionId: origin.id,
      targetOccupantBefore: targetPosition.occupantUnitId ?? null,
      beforePositions: positions.map(position => ({ id: position.id, occupantUnitId: position.occupantUnitId ?? null })),
      identity: {
        roleInstanceId: actor.roleInstanceId,
        currentWeaponInstanceId: actor.currentWeaponInstanceId,
        reserveWeaponInstanceId: actor.reserveWeaponInstanceId,
        hp: actor.hp ?? actor.currentHp ?? actor.health ?? null
      }
    };
  })()`);
  if (!boardTarget) throw new Error("Battlefield did not render an Authority-approved adjacent position for the pending unit.");
  await evaluate(`(() => {
    const button = [...document.querySelectorAll("#board button[data-board-position]")]
      .find(item => item.dataset.boardPosition === ${JSON.stringify(boardTarget.positionId)});
    if (!button) throw new Error("Direct empty battlefield target disappeared.");
    button.click();
    return true;
  })()`);
  const movementPreview = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const step = (window.__ATB_TEST_HOOKS__.state.draft?.steps ?? []).find(item => item.actionId === "prep.swap" && item.targetPositionId === ${JSON.stringify(boardTarget.positionId)});
      if (step && window.__ATB_TEST_HOOKS__.state.planPreview?.accepted) return { targetPositionId: step.targetPositionId, accepted: window.__ATB_TEST_HOOKS__.state.planPreview.accepted };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { targetPositionId: null, accepted: false };
  })()`);
  if (!movementPreview.accepted || movementPreview.targetPositionId !== boardTarget.positionId)
    throw new Error("Clicking an adjacent battlefield position did not create an accepted Authority preview: " + JSON.stringify({ boardTarget, movementPreview }));
  await evaluate(`(async () => {
    const stableDeadline = Date.now() + 5000;
    while (Date.now() < stableDeadline &&
        (window.__ATB_TEST_HOOKS__.battleUi.syncing || !window.__ATB_TEST_HOOKS__.state.draft?.draftId)) {
      await new Promise(resolve => setTimeout(resolve, 50));
    }
    if (window.__ATB_TEST_HOOKS__.battleUi.syncing || !window.__ATB_TEST_HOOKS__.state.draft?.draftId) {
      throw new Error("Accepted movement preview did not settle into a confirmable draft.");
    }
    const confirm = document.querySelector("#actionPanel #submitPlanBtn");
    if (!confirm || confirm.disabled) throw new Error("Accepted movement preview has no enabled confirmation control.");
    confirm.click();
    return true;
  })()`);
  const movementResult = await evaluate(`(async () => {
    const deadline = Date.now() + 60000;
    while (Date.now() < deadline) {
      const positions = window.__ATB_TEST_HOOKS__.state.view?.battle?.positions ?? [];
      const target = positions.find(position => position.id === ${JSON.stringify(boardTarget.positionId)});
      const origin = positions.find(position => position.id === ${JSON.stringify(boardTarget.originPositionId)});
      const actor = (window.__ATB_TEST_HOOKS__.state.view?.ownUnits ?? []).find(unit => unit.unitId === ${JSON.stringify(boardTarget.pendingUnitId)});
      const originExpectedOccupant = ${JSON.stringify(boardTarget.targetOccupantBefore)};
      if (target?.occupantUnitId === ${JSON.stringify(boardTarget.pendingUnitId)} &&
          (origin?.occupantUnitId ?? null) === originExpectedOccupant && actor) {
        return {
          moved: true,
          revision: window.__ATB_TEST_HOOKS__.state.view.revision,
          targetOccupant: target.occupantUnitId,
          originOccupant: origin?.occupantUnitId ?? null,
          identity: {
            roleInstanceId: actor.roleInstanceId,
            currentWeaponInstanceId: actor.currentWeaponInstanceId,
            reserveWeaponInstanceId: actor.reserveWeaponInstanceId,
            hp: actor.hp ?? actor.currentHp ?? actor.health ?? null
          },
          movementEvent: (window.__ATB_TEST_HOOKS__.state.events ?? []).some(event =>
            event.kind === "UnitMoved" || event.kind === "UnitsSwapped")
        };
      }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return {
      moved: false,
      revision: window.__ATB_TEST_HOOKS__.state.view?.revision ?? -1,
      draftId: window.__ATB_TEST_HOOKS__.state.draft?.draftId ?? null,
      draftDepth: window.__ATB_TEST_HOOKS__.state.draft?.depth ?? null,
      planPreview: window.__ATB_TEST_HOOKS__.state.planPreview ?? null,
      syncing: window.__ATB_TEST_HOOKS__.battleUi.syncing,
      submitting: window.__ATB_TEST_HOOKS__.battleUi.submitting,
      composer: window.__ATB_TEST_HOOKS__.battleUi.composer,
      notice: document.querySelector("#notice")?.textContent ?? ""
    };
  })()`);
  if (!movementResult.moved || !movementResult.movementEvent) throw new Error("Confirming an adjacent move/swap did not change authoritative battlefield occupancy and emit its movement event: " + JSON.stringify({ boardTarget, movementResult }));
  for (const key of ["roleInstanceId", "currentWeaponInstanceId", "reserveWeaponInstanceId", "hp"]) {
    if (movementResult.identity[key] !== boardTarget.identity[key]) throw new Error("Moving the character changed its attached " + key + ": " + JSON.stringify({ before: boardTarget.identity, after: movementResult.identity }));
  }
  // Continue from the real post-movement battle state and locate the next legal skill plan.
  // This preserves the confirmed move instead of silently replacing the battle with a new fixture.
  let nextSkillState = await (await fetch(baseUrl + "/api/state")).json();
  let nextSkillCandidate = null;
  for (let step = 0; step < 500 && nextSkillState.view?.status === "Active"; step++) {
    if (nextSkillState.awaitingHuman) {
      nextSkillCandidate = (nextSkillState.availableActions ?? []).find(candidate => candidate.actionId === "combat.use_skill");
      if (nextSkillCandidate) break;
      nextSkillState = (await postJson("/api/intent", { kind: "SubmitPlan", plan: { steps: [] } })).state;
    } else {
      nextSkillState = (await postJson("/api/intent", { kind: "AdvanceTick" })).state;
    }
  }
  if (!nextSkillCandidate) throw new Error("No legal skill plan was available after the confirmed battlefield move.");
  chosenCandidate = nextSkillCandidate;
  skillButtonSelector = '#actionPanel button[data-combat-kind="Skill"][data-skill-instance="' + chosenCandidate.skillInstanceId + '"][data-skill-plan="' + chosenCandidate.skillOrderInstanceId + '"]';
  await send("Page.navigate", { url: baseUrl + "/" });
  const movementReset = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      if (document.querySelector(${JSON.stringify(skillButtonSelector)})) return true;
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return false;
  })()`);
  if (!movementReset) throw new Error("Could not restore the live skill-plan page after confirming the movement.");
  console.log("Browser movement E2E passed: adjacent position confirmed; battlefield occupancy changed; role, weapons and HP remained attached to the same character.");

  const before = await evaluate("window.__ATB_TEST_HOOKS__.state.telemetry.orderActionsDelivered");
  await evaluate(`(() => { const button = document.querySelector(${JSON.stringify(skillButtonSelector)}); if (!button) throw new Error("Exact skill plan action button missing."); button.click(); return true; })()`);
  const draftReady = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const submit = document.querySelector("#submitPlanBtn");
      const selectedStep = (window.__ATB_TEST_HOOKS__.state.draft?.steps ?? []).find(step => step.actionId === "combat.use_skill" && step.skillInstanceId === ${JSON.stringify(chosenCandidate.skillInstanceId)} && step.skillOrderInstanceId === ${JSON.stringify(chosenCandidate.skillOrderInstanceId)});
      if (selectedStep && window.__ATB_TEST_HOOKS__.state.planPreview?.accepted && submit && !submit.disabled) return { depth: window.__ATB_TEST_HOOKS__.state.draft.depth, accepted: window.__ATB_TEST_HOOKS__.state.planPreview.accepted, submitEnabled: !submit.disabled, skillInstanceId: selectedStep.skillInstanceId, skillOrderInstanceId: selectedStep.skillOrderInstanceId };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { depth: window.__ATB_TEST_HOOKS__.state.draft?.depth ?? 0, accepted: window.__ATB_TEST_HOOKS__.state.planPreview?.accepted ?? false, submitEnabled: !document.querySelector("#submitPlanBtn")?.disabled };
  })()`);
  if (!draftReady.depth || !draftReady.accepted || !draftReady.submitEnabled) throw new Error("Selecting a visible skill plan did not produce an accepted, submittable Host draft: " + JSON.stringify(draftReady));
  await evaluate(`(() => { document.querySelector("#submitPlanBtn").click(); return true; })()`);

  const result = await evaluate(`(async () => {
    const deadline = Date.now() + 20000;
    while (Date.now() < deadline) {
      const delivered = window.__ATB_TEST_HOOKS__.state.events?.some(event => event.kind === "OrderActionResolved" && event.outcome === "Delivered" && event.skillInstanceId === ${JSON.stringify(chosenCandidate.skillInstanceId)} && event.skillOrderInstanceId === ${JSON.stringify(chosenCandidate.skillOrderInstanceId)});
      if (delivered && window.__ATB_TEST_HOOKS__.state.telemetry.orderActionsDelivered > ${before}) return { delivered: window.__ATB_TEST_HOOKS__.state.telemetry.orderActionsDelivered, events: window.__ATB_TEST_HOOKS__.state.events.length, revision: window.__ATB_TEST_HOOKS__.state.telemetry.publicRevision };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { delivered: window.__ATB_TEST_HOOKS__.state.telemetry?.orderActionsDelivered ?? 0, events: window.__ATB_TEST_HOOKS__.state.events?.length ?? 0, revision: window.__ATB_TEST_HOOKS__.state.telemetry?.publicRevision ?? -1 };
  })()`);
  if (!(result.delivered > before)) throw new Error("Clicking the skill plan did not produce a Delivered order and telemetry increment: " + JSON.stringify({ before, result }));
  console.log("Browser E2E passed: visible skill plan selected, preview accepted, submitted, and Delivered effect observed; telemetry=" + result.delivered + ", revision=" + result.revision);
} finally {
  socket.close();
}
