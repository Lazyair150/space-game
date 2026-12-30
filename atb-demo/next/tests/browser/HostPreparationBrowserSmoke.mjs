const baseUrl = process.env.ATBDUEL_HOST_URL || "http://127.0.0.1:5189";
const debugUrl = process.env.ATBDUEL_CDP_URL || "http://127.0.0.1:9225/json/list";
console.log("Host preparation browser smoke starting: " + baseUrl);
async function waitForPageTarget() {
  const deadline = Date.now() + 20000;
  while (Date.now() < deadline) {
    try {
      const response = await fetch(debugUrl);
      if (response.ok) {
        const page = (await response.json()).find(target => target.type === "page" && target.url.startsWith(baseUrl));
        if (page?.webSocketDebuggerUrl) return page.webSocketDebuggerUrl;
      }
    } catch {}
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  throw new Error("Chromium did not expose the preparation page through DevTools.");
}
const initial = await (await fetch(baseUrl + "/api/state")).json();
if (!initial.preparation?.view || initial.preparation.view.stage !== "PreparingPlayer0") throw new Error("Host did not start in Player 0 preparation.");
const socket = new WebSocket((await waitForPageTarget()).replace("localhost", "127.0.0.1"));
await new Promise((resolve, reject) => { socket.addEventListener("open", resolve, { once: true }); socket.addEventListener("error", reject, { once: true }); });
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
    const timer = setTimeout(() => { pending.delete(id); reject(new Error("DevTools timed out: " + method)); }, 30000);
    pending.set(id, { resolve, reject, timer });
    socket.send(JSON.stringify({ id, method, params }));
  });
}
async function evaluate(expression) {
  const response = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
  if (response.result.exceptionDetails) throw new Error(response.result.exceptionDetails.text || "Browser evaluation failed.");
  return response.result.result.value;
}

// Shared page helpers, injected into every evaluated expression so the assertions read like the
// preparation workbench a player actually sees.
const helpers = `
  const sleep = (ms) => new Promise(resolve => setTimeout(resolve, ms));
  const topTabs = () => [...document.querySelectorAll("nav.prep-workbench-nav:not(.composition-nav) .prep-workbench-tab")].map(node => node.textContent.trim());
  const subTabs = () => [...document.querySelectorAll("nav.composition-nav .prep-workbench-tab")].map(node => node.textContent.trim());
  const clickTopTab = (name) => {
    const control = topTabs().includes(name) ? [...document.querySelectorAll("nav.prep-workbench-nav:not(.composition-nav) .prep-workbench-tab")].find(node => node.textContent.trim() === name) : null;
    if (!control) throw new Error("Missing workbench tab: " + name + " (available: " + topTabs().join(", ") + ")");
    control.click();
  };
  const clickSubTab = (name) => {
    const control = [...document.querySelectorAll("nav.composition-nav .prep-workbench-tab")].find(node => node.textContent.trim() === name);
    if (!control) throw new Error("Missing composition sub-tab: " + name + " (available: " + subTabs().join(", ") + ")");
    control.click();
  };
  const slotCard = () => document.querySelector(".roster-slot");
  const visibleSelects = (root) => [...root.querySelectorAll(".prep-tab-fields:not([hidden]) select")];
`;

try {
  await send("Page.enable");
  await send("Runtime.enable");
  await send("Page.navigate", { url: baseUrl + "/" });

  // ---- 1. The workbench navigation is the new six-domain shape, not the retired six-tab form. ----
  const boot = await evaluate(`(async () => {
    ${helpers}
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const tabs = topTabs();
      const card = slotCard();
      const characterSelect = card?.querySelector("select");
      if (tabs.length === 5 && characterSelect) {
        return {
          tabs,
          subTabs: subTabs(),
          characterOptions: [...characterSelect.options].filter(option => option.value).length
        };
      }
      await sleep(100);
    }
    return { tabs: topTabs(), subTabs: subTabs(), characterOptions: 0 };
  })()`);
  const expectedTopTabs = ["我的角色个体库", "个体与组成", "部署与阵位", "环境与规则概念", "只读原型目录"];
  const expectedSubTabs = ["身份与原型", "防具组成", "武器组成", "资源模块", "技能与订单"];
  if (JSON.stringify(boot.tabs) !== JSON.stringify(expectedTopTabs)) {
    throw new Error("Preparation workbench navigation does not expose the concept-driven domains: " + JSON.stringify(boot));
  }
  if (JSON.stringify(boot.subTabs) !== JSON.stringify(expectedSubTabs)) {
    throw new Error("Composition sub-panels are missing from the individual composition domain: " + JSON.stringify(boot));
  }
  if (!boot.characterOptions) throw new Error("Owned character individual catalog is empty: " + JSON.stringify(boot));
  console.log("Preparation workbench navigation verified: " + boot.tabs.join(" / ") + " with composition sub-panels " + boot.subTabs.join(" / ") + ".");

  const prototypeCatalog = await evaluate(`(() => {
    ${helpers}
    clickTopTab("只读原型目录");
    const search = document.querySelector(".catalog-search input");
    const category = document.querySelector(".catalog-category select");
    const results = document.querySelector(".catalog-results");
    if (!search || !category || !results) throw new Error("Prototype catalog search controls are missing.");
    const initialCards = [...results.querySelectorAll(".catalog-card")];
    if (initialCards.length < 10) throw new Error("Prototype catalog fixture is unexpectedly small: " + initialCards.length);
    const templateId = initialCards[0].querySelector("code")?.textContent ?? "";
    if (!templateId) throw new Error("Prototype catalog card does not expose its template identity.");
    search.value = templateId;
    search.dispatchEvent(new Event("input", { bubbles: true }));
    const matchedCards = [...results.querySelectorAll(".catalog-card")];
    if (!matchedCards.length || matchedCards.some(card => !card.textContent.includes(templateId))) {
      throw new Error("Prototype catalog search did not match the template identity.");
    }
    category.value = "skills";
    category.dispatchEvent(new Event("change", { bubbles: true }));
    search.value = "__atb_no_matching_skill_template__";
    search.dispatchEvent(new Event("input", { bubbles: true }));
    const noMatchForCrossCategory = results.textContent.includes("没有匹配的原型");
    search.value = "";
    search.dispatchEvent(new Event("input", { bubbles: true }));
    const skillCards = [...results.querySelectorAll(".catalog-card")];
    const skillGroupOnly = results.querySelectorAll(".loadout-section").length === 1
      && results.querySelector(".loadout-section strong")?.textContent.includes("技能定义");
    category.value = "all";
    category.dispatchEvent(new Event("change", { bubbles: true }));
    return {
      initialCount: initialCards.length,
      matchedCount: matchedCards.length,
      noMatchForCrossCategory,
      skillCount: skillCards.length,
      skillGroupOnly,
      restoredCount: results.querySelectorAll(".catalog-card").length
    };
  })()`);
  if (!prototypeCatalog.noMatchForCrossCategory || !prototypeCatalog.skillCount ||
      !prototypeCatalog.skillGroupOnly || prototypeCatalog.restoredCount !== prototypeCatalog.initialCount) {
    throw new Error("Prototype catalog search/category behavior failed: " + JSON.stringify(prototypeCatalog));
  }
  console.log("Prototype catalog search and category filters passed: " + JSON.stringify(prototypeCatalog));

  const orderIdentity = await evaluate(`(() => {
    const first = window.__ATB_TEST_HOOKS__.prepNewOrderId([]);
    const nextAfterDeletion = window.__ATB_TEST_HOOKS__.prepNewOrderId([]);
    return { first, nextAfterDeletion };
  })()`);
  if (!orderIdentity.first.startsWith("order-") || orderIdentity.first === orderIdentity.nextAfterDeletion) {
    throw new Error("A deleted order instance identity could be recycled: " + JSON.stringify(orderIdentity));
  }

  // ---- 2. Environment and rule concepts: single-slot replacement, other slots untouched. ----
  const concept = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("环境与规则概念");
    await sleep(400);
    const cards = [...document.querySelectorAll(".concept-card")];
    const battlefieldCard = cards.find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("battlefield"));
    const select = battlefieldCard?.querySelector("select");
    if (!select) return { error: "battlefield concept selector missing", cards: cards.length };
    const beforeIds = { ...window.__ATB_TEST_HOOKS__.state.concepts.ids };
    const beforeSignatures = { ...window.__ATB_TEST_HOOKS__.state.concepts.signatures };
    const target = [...select.options].map(option => option.value).find(value => value && value !== beforeIds.battlefield);
    if (!target) return { error: "no alternative battlefield concept registered", options: [...select.options].map(option => option.value) };
    select.value = target;
    select.dispatchEvent(new Event("change", { bubbles: true }));
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      if (window.__ATB_TEST_HOOKS__.state?.concepts?.ids?.battlefield === target) break;
      await sleep(100);
    }
    await sleep(500);
    const afterIds = { ...window.__ATB_TEST_HOOKS__.state.concepts.ids };
    const afterSignatures = { ...window.__ATB_TEST_HOOKS__.state.concepts.signatures };
    const otherSlotsHeld = Object.keys(beforeIds).filter(key => key !== "battlefield").every(key => beforeIds[key] === afterIds[key]);
    const capacity = document.querySelector("#prepRoot").textContent.match(/己方阵地节点 \\d+ 个/)?.[0] ?? null;
    // Restore the original battlefield so the rest of the run works on the standard line.
    // The panel re-renders after every replacement, so re-query the live control instead of
    // reusing the detached one: its change handler closes over the concept it was built with.
    const restoreSelect = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("battlefield"))
      ?.querySelector("select");
    if (!restoreSelect) throw new Error("Battlefield concept selector disappeared after replacement.");
    restoreSelect.value = beforeIds.battlefield;
    restoreSelect.dispatchEvent(new Event("change", { bubbles: true }));
    const restoreDeadline = Date.now() + 15000;
    while (Date.now() < restoreDeadline) {
      if (window.__ATB_TEST_HOOKS__.state?.concepts?.ids?.battlefield === beforeIds.battlefield) break;
      await sleep(100);
    }
    await sleep(400);
    return {
      target,
      beforeIds,
      afterIds,
      afterSignatures,
      otherSlotsHeld,
      capacity,
      signatureChanged: afterSignatures.battlefield !== beforeSignatures.battlefield,
      restored: window.__ATB_TEST_HOOKS__.state?.concepts?.ids?.battlefield ?? null,
      registeredSlots: cards.length
    };
  })()`);
  if (concept.error) throw new Error("Concept catalog is not selectable: " + JSON.stringify(concept));
  if (concept.afterIds.battlefield !== concept.target) throw new Error("Concept replacement did not reach the Host projection: " + JSON.stringify(concept));
  if (!concept.otherSlotsHeld) throw new Error("Replacing one concept changed unrelated concept slots: " + JSON.stringify(concept));
  const capabilityLabels = await evaluate(`(() => {
    const details = [...document.querySelectorAll(".concept-card details")]
      .find(node => node.querySelector("summary")?.textContent.includes("能力与迁移"));
    if (details) details.open = true;
    return [...document.querySelectorAll(".concept-capabilities li")].map(node => node.textContent.trim());
  })()`);
  if (!capabilityLabels.length) throw new Error("Concept catalog descriptors are missing visible capability labels.");
  if (!concept.signatureChanged) throw new Error("Concept signature did not change after replacement: " + JSON.stringify(concept));
  if (concept.restored !== concept.beforeIds.battlefield) throw new Error("Could not restore the original battlefield concept: " + JSON.stringify(concept));
  console.log("Concept replacement verified: battlefield -> " + concept.target + " recompiled the signature and the preparation surface re-rendered (" + concept.capacity + "); other concept slots held.");

  // Preparation protocol selection must alter the active seat through its graph, not a UI-side rule.
  const protocolFlow = await evaluate(`(async () => {
    ${helpers}
    async function chooseProtocol(id, targetSeat) {
      const card = [...document.querySelectorAll(".concept-card")]
        .find(node => node.querySelector(".concept-card-head strong")?.textContent.includes("protocol"));
      const select = card?.querySelector("select");
      if (!select || ![...select.options].some(option => option.value === id)) {
        throw new Error("Preparation protocol selector does not expose " + id + ".");
      }
      select.value = id;
      select.dispatchEvent(new Event("change", { bubbles: true }));
      const deadline = Date.now() + 15000;
      let current = null;
      let handoff = null;
      while (Date.now() < deadline) {
        current = await (await fetch("/api/state", { cache: "no-store" })).json();
        handoff = [...document.querySelectorAll("#prepRoot button")]
          .find(node => node.textContent.includes(targetSeat === "Player0" ? "我是玩家一" : "我是玩家二"));
        if (current.concepts?.ids?.protocol === id && handoff) {
          handoff.click();
          break;
        }
        await sleep(100);
      }
      const resumeDeadline = Date.now() + 15000;
      while (Date.now() < resumeDeadline) {
        current = await (await fetch("/api/state", { cache: "no-store" })).json();
        if (current.preparation?.view?.actingSeat === targetSeat) break;
        await sleep(100);
      }
      if (current?.preparation?.view?.actingSeat !== targetSeat ||
          current?.concepts?.ids?.protocol !== id) {
        throw new Error("Preparation protocol handoff did not reach the protocol-selected seat: " + JSON.stringify({
          requested: id, targetSeat, actual: current?.preparation?.view?.actingSeat,
          protocol: current?.concepts?.ids?.protocol
        }));
      }
      const renderDeadline = Date.now() + 10000;
      while (Date.now() < renderDeadline) {
        if (document.querySelector("#prepRoot .prep-workbench-nav")) break;
        await sleep(100);
      }
      if (!document.querySelector("#prepRoot .prep-workbench-nav")) {
        throw new Error("Preparation workbench did not return after the protocol handoff.");
      }
      clickTopTab("环境与规则概念");
      await sleep(300);
      return {
        protocolId: current.preparation?.view?.protocolId,
        stage: current.preparation?.view?.stage,
        actingSeat: current.preparation?.view?.actingSeat,
        initialActingSeat: current.preparation?.view?.initialActingSeat,
        battlefield: current.concepts?.ids?.battlefield,
        phaseGraph: current.concepts?.ids?.phaseGraph,
        tempo: current.concepts?.ids?.tempo,
        visibility: current.concepts?.ids?.visibility,
        ruleSet: current.concepts?.ids?.ruleSet
      };
    }
    const alternate = await chooseProtocol("player-two-first", "Player1");
    const restored = await chooseProtocol("standard", "Player0");
    return { alternate, restored };
  })()`);
  if (protocolFlow.alternate.protocolId !== "player-two-first" ||
      protocolFlow.alternate.stage !== "PreparingPlayer1" ||
      protocolFlow.alternate.actingSeat !== "Player1" ||
      protocolFlow.alternate.initialActingSeat !== "Player1") {
    throw new Error("Alternate preparation protocol did not drive the Player 1-first stage: " + JSON.stringify(protocolFlow.alternate));
  }
  if (protocolFlow.restored.protocolId !== "hot-seat-two-drafts" ||
      protocolFlow.restored.stage !== "PreparingPlayer0" ||
      protocolFlow.restored.actingSeat !== "Player0" ||
      protocolFlow.restored.initialActingSeat !== "Player0") {
    throw new Error("Restoring the standard preparation protocol did not restore Player 0 as the first seat: " + JSON.stringify(protocolFlow.restored));
  }
  for (const slot of ["battlefield", "phaseGraph", "tempo", "visibility", "ruleSet"]) {
    if (protocolFlow.alternate[slot] !== protocolFlow.restored[slot]) {
      throw new Error("Replacing the preparation protocol changed unrelated concept slot " + slot + ".");
    }
  }
  console.log("Preparation protocol UI verified: player-two-first changed the acting seat to Player 1; standard restored Player 0 without changing other concepts.");

  // ---- 3. A player-owned character individual is created and persisted by the Host. ----
  const uniqueCharacterName = "browser owned individual " + Date.now();
  const createdCharacter = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("我的角色个体库");
    await sleep(400);
    const roleSelect = document.querySelector(".character-create-card select");
    const nameInput = document.querySelector(".character-create-card input");
    const createButton = [...document.querySelectorAll(".character-create-card button")].find(node => node.textContent.includes("创建并加入"));
    if (!roleSelect || !nameInput || !createButton) throw new Error("Persistent character creation controls missing.");
    nameInput.value = ${JSON.stringify(uniqueCharacterName)};
    nameInput.dispatchEvent(new Event("input", { bubbles: true }));
    createButton.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      const character = current.characterCollection?.characters?.find(item => item.name === ${JSON.stringify(uniqueCharacterName)});
      if (character) return { id: character.characterInstanceId, roleId: character.roleId, owner: current.characterCollection.owner };
      await sleep(100);
    }
    throw new Error("New character individual was not persisted by the Host.");
  })()`);
  if (!createdCharacter.id || createdCharacter.owner !== "Player0") throw new Error("Character creation returned an invalid owner or identity: " + JSON.stringify(createdCharacter));
  console.log("Persistent character individual created: " + createdCharacter.id + " (" + createdCharacter.roleId + ").");

  // ---- 3b. Character intrinsic attributes are individually editable and survive reload. ----
  const profileEdit = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("我的角色个体库");
    await sleep(350);
    const card = [...document.querySelectorAll(".character-owned-card")]
      .find(node => node.textContent.includes(${JSON.stringify(createdCharacter.id)}));
    const editor = card?.querySelector(".character-instance-profile-editor");
    if (editor) editor.open = true;
    const numeric = [...(editor?.querySelectorAll('input[type="number"]') ?? [])];
    const save = [...(editor?.querySelectorAll("button") ?? [])]
      .find(node => node.textContent.includes("保存角色个体属性"));
    if (!editor || numeric.length < 5 || !save || save.disabled)
      throw new Error("Editable character profile controls are missing or disabled.");
    const before = Number(numeric[1].value);
    numeric[1].value = String(before + 1);
    numeric[1].dispatchEvent(new Event("input", { bubbles: true }));
    const jarStockInput = editor.querySelector('input[data-jar-shape-id="wood"][data-jar-liquid="Yin"]');
    if (!jarStockInput) throw new Error("Five-shape JAR inventory editor is missing.");
    jarStockInput.value = "1";
    jarStockInput.dispatchEvent(new Event("input", { bubbles: true }));
    save.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state", { cache: "no-store" })).json();
      const character = current.characterCollection?.characters?.find(item => item.characterInstanceId === ${JSON.stringify(createdCharacter.id)});
      if (character?.profile?.baseTick === before + 1
        && character.profile.resourceWorld?.jarStocks?.some(stock =>
          stock.shapeId === "wood" && stock.liquid === "Yin" && stock.count === 1)) {
        return { before, after: character.profile.baseTick, revision: current.preparation?.view?.revision, jarStocks: character.profile.resourceWorld.jarStocks };
      }
      await sleep(100);
    }
    throw new Error("Character BaseTick profile update was not persisted by the Host.");
  })()`);
  if (profileEdit.after !== profileEdit.before + 1)
    throw new Error("Character intrinsic profile did not update: " + JSON.stringify(profileEdit));
  await send("Page.reload");
  await new Promise(resolve => setTimeout(resolve, 600));
  const reloadedState = await (await fetch(baseUrl + "/api/state", { cache: "no-store" })).json();
  const reloadedCharacter = reloadedState.characterCollection?.characters
    ?.find(item => item.characterInstanceId === createdCharacter.id);
  const profileAfterReload = reloadedCharacter?.profile?.baseTick ?? null;
  const jarsAfterReload = reloadedCharacter?.profile?.resourceWorld?.jarStocks ?? [];
  if (profileAfterReload !== profileEdit.after)
    throw new Error("Character intrinsic profile did not survive browser reload: " + profileAfterReload + " vs " + profileEdit.after);
  if (!jarsAfterReload.some(stock => stock.shapeId === "wood" && stock.liquid === "Yin" && stock.count === 1))
    throw new Error("Character five-shape JAR stock profile did not survive browser reload.");
  console.log("Character profile edit persisted: BaseTick " + profileEdit.before + " → " + profileEdit.after + ".");

  // ---- 3a. Transfer a second individual to the other seat without creating a replacement. ----
  const transferCandidateName = "browser transferred individual " + Date.now();
  const transferCandidate = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("我的角色个体库");
    await sleep(300);
    const roleSelect = document.querySelector(".character-create-card select");
    const nameInput = document.querySelector(".character-create-card input");
    const createButton = [...document.querySelectorAll(".character-create-card button")].find(node => node.textContent.includes("创建并加入"));
    if (!roleSelect || !nameInput || !createButton) throw new Error("Transfer candidate creation controls missing.");
    roleSelect.value = ${JSON.stringify(createdCharacter.roleId)};
    nameInput.value = ${JSON.stringify(transferCandidateName)};
    nameInput.dispatchEvent(new Event("input", { bubbles: true }));
    createButton.click();
    const deadline = Date.now() + 15000;
    let candidate = null;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      candidate = current.characterCollection?.characters?.find(item => item.name === ${JSON.stringify(transferCandidateName)}) ?? null;
      if (candidate) break;
      await sleep(100);
    }
    if (!candidate) throw new Error("Transfer candidate was not created in Player 0's collection.");
    let transfer = null;
    const transferControlDeadline = Date.now() + 10000;
    while (Date.now() < transferControlDeadline) {
      const card = [...document.querySelectorAll(".character-owned-card")].find(node => node.textContent.includes(candidate.characterInstanceId));
      transfer = [...(card?.querySelectorAll("button") ?? [])].find(node => node.textContent.includes("移交至玩家二"));
      if (transfer && !transfer.disabled) break;
      await sleep(100);
    }
    if (!transfer || transfer.disabled) throw new Error("Un-deployed character does not expose an enabled cross-seat transfer control.");
    transfer.click();
    const transferDeadline = Date.now() + 15000;
    while (Date.now() < transferDeadline) {
      const current = await (await fetch("/api/state", { cache: "no-store" })).json();
      const stillRendered = [...document.querySelectorAll(".character-owned-card")]
        .some(node => node.textContent.includes(candidate.characterInstanceId));
      if (!current.characterCollection?.characters?.some(item => item.characterInstanceId === candidate.characterInstanceId)
          && !stillRendered) {
        return {
          id: candidate.characterInstanceId,
          roleId: candidate.roleId,
          sourceOwner: current.characterCollection?.owner,
          notice: document.querySelector(".prep-notice")?.textContent ?? ""
        };
      }
      await sleep(100);
    }
    throw new Error("Transferred individual remained in the source seat's collection.");
  })()`);
  if (!transferCandidate.id || transferCandidate.sourceOwner !== "Player0") {
    throw new Error("Cross-seat transfer did not remove the same individual from Player 0: " + JSON.stringify(transferCandidate));
  }
  console.log("Cross-seat individual transfer initiated: " + transferCandidate.id + " keeps template " + transferCandidate.roleId + ".");

  // ---- 4. Identity and prototype are layered: instance id and template id never share one slot. ----
  const identity = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("个体与组成");
    await sleep(400);
    clickSubTab("身份与原型");
    await sleep(400);
    const card = slotCard();
    const selects = visibleSelects(card);
    if (selects.length !== 1) throw new Error("Expected exactly one character individual selector, found " + selects.length + ".");
    const option = [...selects[0].options].find(item => item.value === ${JSON.stringify(createdCharacter.id)} && !item.disabled);
    if (!option) throw new Error("Newly created owned character is not selectable for the match roster.");
    selects[0].value = option.value;
    selects[0].dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(700);
    const prototype = slotCard().querySelector(".prototype-card");
    const text = (prototype?.textContent ?? "").replace(/\\s+/g, " ");
    return {
      instanceId: /个体 ID：\\S+/.exec(text)?.[0] ?? null,
      templateId: /模板 ID：\\S+/.exec(text)?.[0] ?? null,
      readOnlyLabelled: /只读/.test(text),
      text: text.slice(0, 240)
    };
  })()`);
  if (!identity.instanceId || !identity.instanceId.includes(createdCharacter.id)) throw new Error("Character instance identity is not shown separately: " + JSON.stringify(identity));
  if (!identity.templateId || identity.templateId.includes(createdCharacter.id)) throw new Error("Read-only prototype identity is not shown separately: " + JSON.stringify(identity));
  if (!identity.readOnlyLabelled) throw new Error("Prototype card is not labelled as a read-only template: " + JSON.stringify(identity));
  console.log("Identity layering verified: " + identity.instanceId + " + " + identity.templateId + " (read-only prototype).");
  // ---- 4a. Empty armor is a legal, explicitly described zero-pool baseline. ----
  const armorAbsence = await evaluate(`(async () => {
    ${helpers}
    clickSubTab("防具组成");
    await sleep(500);
    return [...slotCard().querySelectorAll(".absent-state")].map(node => node.textContent.trim()).join(" ");
  })()`);
  if (!armorAbsence.includes("空甲") || !armorAbsence.includes("0 甲池") || !armorAbsence.includes("全通道基线")) {
    throw new Error("Empty armor is not rendered as the legal zero-pool baseline: " + armorAbsence);
  }
  console.log("Empty armor state verified: zero armor pool and seven-channel baseline are explicit.");

  // ---- 4b. Armor inventory UI creates, edits and deletes an independent armor individual. ----
  const armorInventory = await evaluate(`(async () => {
    ${helpers}
    let snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
    const definition = snapshot.preparation?.armors?.[0];
    if (!definition) throw new Error("No armor template is available for the inventory UI smoke.");
    const beforeIds = new Set((snapshot.characterCollection?.armors ?? []).map(item => item.instanceId));
    clickTopTab("我的角色个体库");
    await sleep(350);
    let box = [...document.querySelectorAll(".loadout-section")]
      .find(section => section.querySelector("h3")?.textContent.includes("防具个体库存"));
    let select = box?.querySelector(".library-add select");
    let create = [...(box?.querySelectorAll("button") ?? [])]
      .find(node => node.textContent.trim() === "创建防具个体");
    if (!select || !create) throw new Error("Armor individual creation controls are missing.");
    select.value = definition.id;
    create.click();
    let created = null;
    const createDeadline = Date.now() + 10000;
    while (Date.now() < createDeadline) {
      snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
      created = (snapshot.characterCollection?.armors ?? [])
        .find(item => item.definitionId === definition.id && !beforeIds.has(item.instanceId));
      if (created) break;
      await sleep(100);
    }
    if (!created) throw new Error("Armor individual creation did not persist.");
    clickTopTab("我的角色个体库");
    await sleep(250);
    box = [...document.querySelectorAll(".loadout-section")]
      .find(section => section.querySelector("h3")?.textContent.includes("防具个体库存"));
    let item = [...(box?.querySelectorAll(".loadout-item") ?? [])]
      .find(node => node.textContent.includes(created.instanceId));
    const editor = item?.querySelector("details");
    if (!editor) throw new Error("Armor individual profile editor is missing.");
    editor.open = true;
    const nameInput = editor.querySelector('input[type="text"]');
    const expectedName = "Browser Armor Individual";
    if (!nameInput) throw new Error("Armor individual name editor is missing.");
    nameInput.value = expectedName;
    nameInput.dispatchEvent(new Event("input", { bubbles: true }));
    const save = [...editor.querySelectorAll("button")]
      .find(node => node.textContent.trim() === "保存防具个体属性");
    if (!save) throw new Error("Armor profile save control is missing.");
    save.click();
    const updateDeadline = Date.now() + 10000;
    while (Date.now() < updateDeadline) {
      snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
      const updated = (snapshot.characterCollection?.armors ?? [])
        .find(candidate => candidate.instanceId === created.instanceId);
      if (updated?.profile?.name === expectedName) break;
      await sleep(100);
    }
    const updated = (snapshot.characterCollection?.armors ?? [])
      .find(candidate => candidate.instanceId === created.instanceId);
    if (updated?.profile?.name !== expectedName)
      throw new Error("Armor individual profile edit did not persist: " + JSON.stringify(updated));
    clickTopTab("我的角色个体库");
    await sleep(250);
    box = [...document.querySelectorAll(".loadout-section")]
      .find(section => section.querySelector("h3")?.textContent.includes("防具个体库存"));
    item = [...(box?.querySelectorAll(".loadout-item") ?? [])]
      .find(node => node.textContent.includes(created.instanceId));
    const remove = [...(item?.querySelectorAll("button") ?? [])]
      .find(node => node.textContent.trim() === "删除");
    if (!remove || remove.disabled) throw new Error("Unused armor individual cannot be deleted from its inventory card.");
    remove.click();
    const deleteDeadline = Date.now() + 10000;
    while (Date.now() < deleteDeadline) {
      snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
      if (!(snapshot.characterCollection?.armors ?? []).some(candidate => candidate.instanceId === created.instanceId)) break;
      await sleep(100);
    }
    if ((snapshot.characterCollection?.armors ?? []).some(candidate => candidate.instanceId === created.instanceId))
      throw new Error("Armor individual deletion did not persist.");
    return { instanceId: created.instanceId, profileName: expectedName, deleted: true };
  })()`);
  if (!armorInventory.deleted || armorInventory.profileName !== "Browser Armor Individual")
    throw new Error("Armor inventory UI CRUD did not complete: " + JSON.stringify(armorInventory));
  console.log("Armor inventory UI verified: create, edit individual profile and delete.");

  // ---- 5. Weapons: equip two distinct owned instances, not shared templates. ----
  const weapons = await evaluate(`(async () => {
    ${helpers}
    let snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
    const selectedRoleId = ${JSON.stringify(createdCharacter.roleId)};
    const selectedRole = snapshot.preparation?.roles?.find(item => item.id === selectedRoleId);
    if (!selectedRole) throw new Error("Selected character's role definition is missing from the preparation projection.");
    const allowedCategories = new Set(selectedRole.weaponCategories ?? []);
    const compatibleDefinitions = (snapshot.preparation?.weapons ?? [])
      .filter(weapon => allowedCategories.has(weapon.category));
    const incompatibleDefinition = (snapshot.preparation?.weapons ?? [])
      .find(weapon => !allowedCategories.has(weapon.category));
    if (!compatibleDefinitions.length) throw new Error("No compatible weapon templates exist for the selected role.");

    async function createOwnedWeapon(definitionId) {
      const beforeCount = (snapshot.characterCollection?.weapons ?? [])
        .filter(item => item.definitionId === definitionId).length;
      clickTopTab("我的角色个体库");
      await sleep(350);
      const box = [...document.querySelectorAll(".loadout-section")]
        .find(section => section.querySelector("h3")?.textContent.includes("武器个体库存"));
      const select = box?.querySelector(".library-add select");
      const create = [...(box?.querySelectorAll("button") ?? [])]
        .find(node => node.textContent.trim() === "创建武器个体");
      if (!select || !create) throw new Error("Independent weapon inventory creation controls are missing.");
      select.value = definitionId;
      create.click();
      const deadline = Date.now() + 10000;
      while (Date.now() < deadline) {
        snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
        if ((snapshot.characterCollection?.weapons ?? [])
          .filter(item => item.definitionId === definitionId).length > beforeCount) return;
        await sleep(100);
      }
      throw new Error("Weapon instance creation did not persist for definition " + definitionId);
    }

    await createOwnedWeapon(compatibleDefinitions[0].id);
    await createOwnedWeapon((compatibleDefinitions[1] ?? compatibleDefinitions[0]).id);
    if (incompatibleDefinition) await createOwnedWeapon(incompatibleDefinition.id);

    clickTopTab("个体与组成");
    clickSubTab("武器组成");
    await sleep(500);
    snapshot = await (await fetch("/api/state", { cache: "no-store" })).json();
    const ownedWeapons = snapshot.characterCollection?.weapons ?? [];
    const compatibleInstances = ownedWeapons.filter(weapon => allowedCategories.has(weapon.category));
    const incompatibleInstance = incompatibleDefinition
      ? ownedWeapons.find(weapon => weapon.definitionId === incompatibleDefinition.id)
      : null;
    const selects = visibleSelects(slotCard());
    if (selects.length !== 2) throw new Error("Current/reserve weapon individual selectors missing: " + selects.length);
    const eligibleOptions = [...selects[0].options].filter(option => option.value && !option.disabled);
    const visibleWeaponIds = new Set(eligibleOptions.map(option => option.value));
    if (eligibleOptions.some(option => !compatibleInstances.some(weapon => weapon.instanceId === option.value))) {
      throw new Error("Weapon selector exposed a non-owned or incompatible weapon individual.");
    }
    if (incompatibleInstance && visibleWeaponIds.has(incompatibleInstance.instanceId)) {
      throw new Error("Incompatible weapon instance remained selectable: " + incompatibleInstance.instanceId);
    }
    const unarmed = [...selects[0].options].find(option => option.value === "");
    const current = eligibleOptions.map(option => ownedWeapons.find(weapon => weapon.instanceId === option.value))
      .find(Boolean);
    if (!current) throw new Error("No eligible owned weapon instance for the selected role categories.");
    selects[0].value = current.instanceId;
    selects[0].dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(400);
    const again = visibleSelects(slotCard());
    const reserveOption = [...again[1].options].find(option =>
      option.value && option.value !== current.instanceId && !option.disabled);
    if (!reserveOption) throw new Error("No distinct reserve weapon individual.");
    again[1].value = reserveOption.value;
    again[1].dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(400);
    const reserve = ownedWeapons.find(weapon => weapon.instanceId === reserveOption.value);
    return {
      current: current.instanceId,
      reserve: reserve?.instanceId ?? null,
      unarmedLabel: unarmed?.textContent ?? null,
      allowedCategories: [...allowedCategories],
      incompatibleDefinitionId: incompatibleDefinition?.id ?? null,
      incompatibleHidden: !incompatibleInstance || !visibleWeaponIds.has(incompatibleInstance.instanceId)
    };
  })()`);
  if (!weapons.unarmedLabel || !weapons.unarmedLabel.includes("空武器槽")) throw new Error("Empty weapon slot is not presented as a legal unarmed state: " + JSON.stringify(weapons));
  if (weapons.current === weapons.reserve) throw new Error("Current and reserve weapon must be distinct individuals: " + JSON.stringify(weapons));
  if (!weapons.incompatibleHidden) throw new Error("Incompatible weapon category was not filtered from the candidate list: " + JSON.stringify(weapons));
  console.log("Weapon inventory and composition verified: distinct owned instance IDs " + weapons.current + " / " + weapons.reserve + ", allowed categories " + weapons.allowedCategories.join(", ") + ", incompatible template hidden " + weapons.incompatibleDefinitionId + ".");


  // ---- 6. Resource modules stay in their own composition sub-panel. ----
  const resources = await evaluate(`(async () => {
    ${helpers}
    clickSubTab("资源模块");
    await sleep(600);
    const labels = [...slotCard().querySelectorAll("button")].map(node => node.textContent.trim());
    return {
      producerLibrary: labels.some(text => text.includes("从生产器库添加")),
      workbenchLibrary: labels.some(text => text.includes("从工作台库添加")),
      emptyProducerState: [...slotCard().querySelectorAll(".absent-state")].some(node => node.textContent.includes("无生产器模块")),
      emptyWorkbenchState: [...slotCard().querySelectorAll(".absent-state")].some(node => node.textContent.includes("无工作台模块")),
      sections: [...slotCard().querySelectorAll(".loadout-section")].length
    };
  })()`);
  if (!resources.producerLibrary || !resources.workbenchLibrary) throw new Error("Producer/workbench module editors are missing: " + JSON.stringify(resources));
  if (!resources.emptyProducerState || !resources.emptyWorkbenchState) throw new Error("Empty producer/workbench compositions are not explicit absence states: " + JSON.stringify(resources));
  console.log("Resource module sub-panel verified: producer and workbench libraries present.");

  // ---- 7. Save the slot, then confirm skill instances belong to the character individual. ----
  const saved = await evaluate(`(async () => {
    ${helpers}
    clickSubTab("身份与原型");
    await sleep(400);
    const save = [...slotCard().querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!save) throw new Error("Save slot control missing.");
    save.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state", { cache: "no-store" })).json();
      const slot = current.preparation?.view?.draftSlots?.[0];
      const savedLoadout = current.characterCollection?.characters
        ?.find(item => item.characterInstanceId === slot?.characterInstanceId)?.loadout ?? null;
      if (slot?.roleId && slot.currentWeaponId && savedLoadout?.currentWeaponInstanceId) {
        return {
          characterInstanceId: slot.characterInstanceId,
          roleId: slot.roleId,
          currentWeaponId: slot.currentWeaponId,
          reserveWeaponId: slot.reserveWeaponId,
          cell: slot.cell,
          currentWeaponSkillInstanceIds: slot.currentWeaponSkillInstanceIds ?? [],
          characterSkillInstanceIds: slot.characterSkillInstanceIds ?? [],
          effectiveAttributes: slot.effectiveAttributes ?? null,
          libraryCount: current.preparation?.view?.skillInventory?.instances?.length ?? 0,
          savedLoadout,
          revision: current.preparation.view.revision
        };
      }
      await sleep(100);
    }
    return null;
  })()`);
  if (!saved) throw new Error("Slot configuration never reached the Host projection.");
  if (saved.characterInstanceId !== createdCharacter.id || saved.roleId !== createdCharacter.roleId) throw new Error("Saved slot lost the character individual identity: " + JSON.stringify(saved));
  if (saved.savedLoadout?.currentWeaponInstanceId !== weapons.current ||
      saved.savedLoadout?.reserveWeaponInstanceId !== weapons.reserve ||
      saved.savedLoadout?.currentWeaponInstanceId === saved.savedLoadout?.reserveWeaponInstanceId) {
    throw new Error("Saved slot did not keep the chosen weapon individuals: " + JSON.stringify({ saved, weapons }));
  }
  if (saved.savedLoadout?.characterInstanceId !== createdCharacter.id ||
      saved.savedLoadout?.currentWeaponId !== saved.currentWeaponId ||
      saved.savedLoadout?.reserveWeaponId !== saved.reserveWeaponId) {
    throw new Error("Composition did not write back to the owned character individual: " + JSON.stringify(saved));
  }
  if (!saved.libraryCount) throw new Error("Active player seat exposes no independent skill inventory: " + JSON.stringify(saved));
  const effective = saved.effectiveAttributes;
  if (!effective
      || effective.characterInstanceId !== saved.characterInstanceId
      || effective.effectiveTickTarget !== effective.baseTick + effective.currentWeaponTickModifier
      || !effective.currentWeapon
      || effective.currentWeapon.instanceId !== weapons.current
      || !effective.characterTemplateDefaults
      || !effective.characterIndividualValues
      || !effective.weaponProfileSources?.some(source => source.isCurrent && source.instanceId === weapons.current)
      || !Array.isArray(effective.armorProfileSources)) {
    throw new Error("Authority effective-attribute projection is missing or inconsistent: " + JSON.stringify(effective));
  }
  console.log("Slot persisted with Authority effective attributes and template/individual source views: BaseTick " + effective.baseTick
    + " + Weapon TickModifier " + effective.currentWeaponTickModifier
    + " = " + effective.effectiveTickTarget + "; weapon source " + effective.currentWeapon.instanceId + ".");
  const sourcePresentation = await evaluate(`(async () => {
    ${helpers}
    let card = slotCard();
    const cancel = [...card.querySelectorAll("button")].find(node => node.textContent.trim() === "取消修改");
    if (cancel) {
      cancel.click();
      await sleep(400);
      card = slotCard();
    }
    const details = [...card.querySelectorAll("details")];
    const sourcePanel = details.find(item => item.querySelector("summary")?.textContent.includes("模板默认值与个体本体属性"));
    if (!sourcePanel) return { found: false, text: card.innerText };
    sourcePanel.open = true;
    return { found: true, text: sourcePanel.innerText || sourcePanel.textContent || "" };
  })()`);
  for (const label of ["角色模板：", "角色个体：", "角色资源模板：", "角色资源个体：", "当前武器（", "当前武器最终生效："]) {
    if (!sourcePresentation.found || !sourcePresentation.text.includes(label)) {
      throw new Error("Rendered source panel is missing " + label + ": " + JSON.stringify(sourcePresentation));
    }
  }

  // ---- 7b. Replacing the slot occupant releases the previous occupant's equipment. ----
  // A character that leaves the roster must not keep an individual installed: the weapon,
  // armor and skill instances it used have to return to the available pool, otherwise the
  // next occupant is refused with a false "already equipped by another character" report.
  const successorName = "browser slot successor " + Date.now();
  const successor = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("我的角色个体库");
    await sleep(400);
    const roleSelect = document.querySelector(".character-create-card select");
    const nameInput = document.querySelector(".character-create-card input");
    const createButton = [...document.querySelectorAll(".character-create-card button")].find(node => node.textContent.includes("创建并加入"));
    if (!roleSelect || !nameInput || !createButton) throw new Error("Successor creation controls missing.");
    roleSelect.value = ${JSON.stringify(createdCharacter.roleId)};
    nameInput.value = ${JSON.stringify(successorName)};
    nameInput.dispatchEvent(new Event("input", { bubbles: true }));
    createButton.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      const character = current.characterCollection?.characters?.find(item => item.name === ${JSON.stringify(successorName)});
      if (character) return { id: character.characterInstanceId, roleId: character.roleId };
      await sleep(100);
    }
    throw new Error("The successor individual was not persisted by the Host.");
  })()`);
  if (!successor.id) throw new Error("The successor individual could not be created: " + JSON.stringify(successor));

  const replaceOccupant = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("个体与组成");
    await sleep(600);
    const edit = [...slotCard().querySelectorAll("button")].find(node => node.textContent.includes("修改此槽位"));
    if (!edit) throw new Error("Saved slot does not offer an edit control.");
    edit.click();
    await sleep(700);
    clickSubTab("身份与原型");
    await sleep(600);
    const labelledSelect = (labelText) => {
      const label = [...slotCard().querySelectorAll("label")].find(node => node.textContent.includes(labelText));
      return label?.querySelector("select") ?? null;
    };
    const characterSelect = labelledSelect("我的角色个体");
    if (!characterSelect || ![...characterSelect.options].some(option => option.value === ${JSON.stringify(successor.id)})) {
      throw new Error("The character individual selector does not offer the successor.");
    }
    if (!characterSelect) throw new Error("The character individual selector does not offer the successor.");
    characterSelect.value = ${JSON.stringify(successor.id)};
    characterSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(700);
    clickSubTab("武器组成");
    await sleep(700);
    const currentWeaponSelect = labelledSelect("当前武器个体");
    if (!currentWeaponSelect || ![...currentWeaponSelect.options].some(option => option.value === ${JSON.stringify(weapons.current)})) {
      throw new Error("The weapon individual of the replaced occupant is still unavailable for the successor.");
    }
    currentWeaponSelect.value = ${JSON.stringify(weapons.current)};
    currentWeaponSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(600);
    const reserveWeaponSelect = labelledSelect("备用武器个体");
    if (!reserveWeaponSelect || ![...reserveWeaponSelect.options].some(option => option.value === ${JSON.stringify(weapons.reserve)})) {
      throw new Error("The reserve weapon individual of the replaced occupant is still unavailable for the successor.");
    }
    reserveWeaponSelect.value = ${JSON.stringify(weapons.reserve)};
    reserveWeaponSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(600);
    const save = [...slotCard().querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!save) throw new Error("Save slot control missing after replacing the occupant.");
    save.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state", { cache: "no-store" })).json();
      const slot = current.preparation?.view?.draftSlots?.[0];
      const loadout = current.characterCollection?.characters
        ?.find(item => item.characterInstanceId === slot?.characterInstanceId)?.loadout ?? null;
      if (slot?.characterInstanceId === ${JSON.stringify(successor.id)}
        && loadout?.currentWeaponInstanceId === ${JSON.stringify(weapons.current)}) {
        const previous = current.characterCollection?.characters
          ?.find(item => item.characterInstanceId === ${JSON.stringify(createdCharacter.id)}) ?? null;
        return {
          characterInstanceId: slot.characterInstanceId,
          weaponInstanceId: loadout.currentWeaponInstanceId,
          previousReleased: !previous?.loadout,
          notice: document.querySelector(".prep-notice")?.textContent ?? ""
        };
      }
      await sleep(100);
    }
    return {
      characterInstanceId: null,
      previousReleased: false,
      notice: document.querySelector(".prep-notice")?.textContent ?? ""
    };
  })()`);
  if (replaceOccupant.characterInstanceId !== successor.id) {
    throw new Error("Replacing the slot occupant did not release the previous occupant's equipment: " + JSON.stringify(replaceOccupant));
  }
  if (!replaceOccupant.previousReleased) {
    throw new Error("The replaced occupant still holds an installed composition: " + JSON.stringify(replaceOccupant));
  }
  console.log("Slot occupant replacement released the previous occupant's equipment: " + replaceOccupant.weaponInstanceId + " moved to " + successor.id + ".");

  // The original occupant goes back into the slot so the remaining flow keeps its subject.
  const restoreOccupant = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("个体与组成");
    await sleep(500);
    const edit = [...slotCard().querySelectorAll("button")].find(node => node.textContent.includes("修改此槽位"));
    if (edit) {
      edit.click();
      await sleep(700);
    }
    clickSubTab("身份与原型");
    await sleep(700);
    const labelledSelect = (labelText) => {
      const label = [...slotCard().querySelectorAll("label")].find(node => node.textContent.includes(labelText));
      return label?.querySelector("select") ?? null;
    };
    const characterSelect = labelledSelect("我的角色个体");
    if (!characterSelect || ![...characterSelect.options].some(option => option.value === ${JSON.stringify(createdCharacter.id)})) {
      throw new Error("The character individual selector does not offer the previous occupant.");
    }
    characterSelect.value = ${JSON.stringify(createdCharacter.id)};
    characterSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(700);
    clickSubTab("武器组成");
    await sleep(700);
    const currentWeaponSelect = labelledSelect("当前武器个体");
    if (!currentWeaponSelect) throw new Error("The weapon individual is not selectable for the restored occupant.");
    currentWeaponSelect.value = ${JSON.stringify(weapons.current)};
    currentWeaponSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(600);
    const reserveWeaponSelect = labelledSelect("备用武器个体");
    if (!reserveWeaponSelect) throw new Error("The reserve weapon individual is not selectable for the restored occupant.");
    reserveWeaponSelect.value = ${JSON.stringify(weapons.reserve)};
    reserveWeaponSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(600);
    const save = [...slotCard().querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!save) throw new Error("Save slot control missing after restoring the occupant.");
    save.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state", { cache: "no-store" })).json();
      const slot = current.preparation?.view?.draftSlots?.[0];
      const loadout = current.characterCollection?.characters
        ?.find(item => item.characterInstanceId === slot?.characterInstanceId)?.loadout ?? null;
      if (slot?.characterInstanceId === ${JSON.stringify(createdCharacter.id)}
        && loadout?.currentWeaponInstanceId === ${JSON.stringify(weapons.current)}) {
        return { characterInstanceId: slot.characterInstanceId, weaponInstanceId: loadout.currentWeaponInstanceId };
      }
      await sleep(100);
    }
    return { characterInstanceId: null };
  })()`);
  if (restoreOccupant.characterInstanceId !== createdCharacter.id) {
    throw new Error("The original occupant could not take the slot back: " + JSON.stringify(restoreOccupant));
  }

  // ---- 8. Skill instances and their automatic Jar tiers live in their own sub-panel. ----
  const skills = await evaluate(`(async () => {
    ${helpers}
    const edit = [...slotCard().querySelectorAll("button")].find(node => node.textContent.includes("修改此槽位"));
    if (!edit) throw new Error("Saved slot does not offer an edit control.");
    edit.click();
    await sleep(700);
    clickSubTab("技能与订单");
    await sleep(700);
    const card = slotCard();
    const groupCards = [...card.querySelectorAll(".loadout-item")].filter(item => /^(角色技能槽|当前武器技能槽|备用武器技能槽)$/.test((item.querySelector(".loadout-item-head strong")?.textContent ?? "").trim()));
    const groups = groupCards.map(item => ({
      label: item.querySelector(".loadout-item-head strong").textContent.trim(),
      options: item.querySelector("select") ? [...item.querySelector("select").options].map(option => option.value).filter(Boolean) : []
    }));
    const skillCards = [...card.querySelectorAll("[data-skill-instance-id]")];
    const tierText = skillCards.map(node => node.textContent).join(" ");
    const group = groupCards.find(item => {
      const select = item.querySelector("select");
      return select && [...select.options].some(option => option.value && !option.disabled);
    });
    if (!group) throw new Error("No skill slot group offers an installable skill instance.");
    const groupSelect = group.querySelector("select");
    const option = [...groupSelect.options].find(item => item.value && !item.disabled);
    groupSelect.value = option.value;
    groupSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(600);
    return {
      groups: groups.map(entry => entry.label + "=" + entry.options.length),
      skillCardCount: skillCards.length,
      tierThresholdsVisible: /Lv\\.\\d+/.test(tierText) && /Jar/.test(tierText),
      emptyOrderState: /订单槽为空/.test(tierText),
      manualLevelControl: !!card.querySelector('input[type="number"]'),
      manualEffectProfileEditor: !!card.querySelector(".skill-effect-profile-editor"),
      installedGroup: group.querySelector(".loadout-item-head strong").textContent.trim(),
      installedSkillInstanceId: option.value
    };
  })()`);
  if (!skills.skillCardCount) throw new Error("Skill instance archive is empty for the deployed individual: " + JSON.stringify(skills));
  if (!skills.tierThresholdsVisible) throw new Error("Skill tier archive does not expose automatic Jar thresholds: " + JSON.stringify(skills));
  if (!skills.emptyOrderState) throw new Error("An empty skill order collection is not rendered as an explicit absence state: " + JSON.stringify(skills));
  if (skills.manualLevelControl || skills.manualEffectProfileEditor) throw new Error("Skill levels must be derived from delivered Jars, not edited by hand: " + JSON.stringify(skills));
  console.log("Skill instance archive verified: " + skills.skillCardCount + " seat-owned instances, tiers derived from Jar totals (" + skills.groups.join(", ") + ").");

  // ---- 9. Install the skill and confirm it round-trips through the Host. ----
  const installed = await evaluate(`(async () => {
    ${helpers}
    const save = [...slotCard().querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!save) throw new Error("Save slot control missing after skill installation.");
    save.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      const slot = current.preparation?.view?.draftSlots?.[0];
      const installedIds = [
        ...(slot?.characterSkillInstanceIds ?? []),
        ...(slot?.currentWeaponSkillInstanceIds ?? []),
        ...(slot?.reserveWeaponSkillInstanceIds ?? [])
      ];
      if (installedIds.includes(${JSON.stringify(skills.installedSkillInstanceId)})) {
        return {
          characterSkillInstanceIds: slot.characterSkillInstanceIds ?? [],
          currentWeaponSkillInstanceIds: slot.currentWeaponSkillInstanceIds ?? [],
          reserveWeaponSkillInstanceIds: slot.reserveWeaponSkillInstanceIds ?? [],
          currentWeaponId: slot.currentWeaponId,
          currentWeaponInstanceId: slot.currentWeaponInstanceId,
          characterInstanceId: slot.characterInstanceId,
          effectiveAttributes: slot.effectiveAttributes
        };
      }
      await sleep(100);
    }
    return null;
  })()`);
  if (!installed) throw new Error("Installed skill instance never reached the Host projection: " + JSON.stringify(skills));
  if (installed.currentWeaponInstanceId !== weapons.current || installed.characterInstanceId !== createdCharacter.id) throw new Error("Skill installation changed the character or weapon individual identity: " + JSON.stringify(installed));
  if (!installed.effectiveAttributes?.installedSkillSources?.some(source =>
    source.skill.instanceId === skills.installedSkillInstanceId)) {
    throw new Error("Authority source projection did not include the installed skill instance: " + JSON.stringify(installed.effectiveAttributes));
  }
  console.log("Skill installation persisted and appears in the Authority source view: " + skills.installedSkillInstanceId + " in slot " + skills.installedGroup + ".");

  const deployedTransferState = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("我的角色个体库");
    await sleep(400);
    const card = [...document.querySelectorAll(".character-owned-card")]
      .find(node => node.textContent.includes(${JSON.stringify(createdCharacter.id)}));
    const transfer = [...(card?.querySelectorAll("button") ?? [])]
      .find(node => node.textContent.includes("移交至玩家二"));
    return { found: !!transfer, disabled: transfer?.disabled ?? null };
  })()`);
  if (!deployedTransferState.found || deployedTransferState.disabled !== true) {
    throw new Error("A character still deployed in the active roster must not be transferable: " + JSON.stringify(deployedTransferState));
  }
  await evaluate(`(() => { ${helpers} clickTopTab("个体与组成"); clickSubTab("技能与订单"); })()`);

  // ---- 10. Locking stays gated on every character having a battlefield position. ----
  const lockBeforeFormation = await evaluate(`(() => [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定") && node.textContent.includes("玩家一"))?.disabled ?? null)()`);
  if (lockBeforeFormation !== true) throw new Error("A character team must not lock before every character receives a battlefield position.");

  // ---- 11. Deployment and battlefield position are separate operations. ----
  const formation = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("部署与阵位");
    await sleep(700);
    const nodes = [...document.querySelectorAll(".formation-node")];
    const slot = document.querySelector(".formation-slot");
    const select = slot?.querySelector("select");
    if (!select) throw new Error("Independent battlefield formation selector missing.");
    const currentCell = select.value;
    const option = [...select.options].find(item => item.value && item.value !== currentCell && !item.disabled);
    if (!option) return { error: "No alternate battlefield position available.", options: [...select.options].map(item => item.value) };
    const chosenCell = Number(option.value);
    select.value = option.value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(600);
    const save = [...document.querySelectorAll(".formation-slot button")].find(node => node.textContent.includes("保存此角色的战场位置"));
    if (!save || save.disabled) throw new Error("Independent formation save control missing or disabled.");
    save.click();
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      const slotState = current.preparation?.view?.draftSlots?.[0];
      if (slotState?.cell === chosenCell) {
        return {
          cell: slotState.cell,
          chosenCell,
          roleId: slotState.roleId,
          currentWeaponId: slotState.currentWeaponId,
          currentWeaponInstanceId: slotState.currentWeaponInstanceId,
          characterInstanceId: slotState.characterInstanceId,
          nodeCount: nodes.length,
          adjacencyShown: nodes.some(node => /邻接/.test(node.textContent)),
          occupancyShown: nodes.some(node => /占用|空节点/.test(node.textContent))
        };
      }
      await sleep(100);
    }
    return { error: "formation save never reached the Host", nodes: nodes.length };
  })()`);
  if (formation.error) throw new Error("Formation workspace failed: " + JSON.stringify(formation));
  if (formation.cell !== formation.chosenCell) throw new Error("Formation save did not move the character to the chosen position: " + JSON.stringify(formation));
  if (formation.roleId !== createdCharacter.roleId || formation.currentWeaponInstanceId !== weapons.current || formation.characterInstanceId !== createdCharacter.id) throw new Error("Independent formation update changed character identity/loadout: " + JSON.stringify(formation));
  if (!formation.nodeCount || !formation.adjacencyShown || !formation.occupancyShown) throw new Error("Battlefield node topology is not rendered with adjacency and occupancy: " + JSON.stringify(formation));

  const lockAfterFormation = await evaluate(`(() => [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定") && node.textContent.includes("玩家一"))?.disabled ?? null)()`);
  if (lockAfterFormation !== false) throw new Error("Completing formation did not enable the seat lock control.");

  // ---- 12. Complete a true 1v1 preparation through the browser and compile it into battle. ----
  const oneVsOne = await evaluate(`(async () => {
    ${helpers}
    clickTopTab("环境与规则概念");
    await sleep(400);
    const battlefieldCard = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("battlefield"));
    const battlefieldSelect = battlefieldCard?.querySelector("select");
    if (!battlefieldSelect || ![...battlefieldSelect.options].some(option => option.value === "duel")) {
      throw new Error("One-node-per-side duel battlefield concept is unavailable for the 1v1 full-flow test.");
    }
    battlefieldSelect.value = "duel";
    battlefieldSelect.dispatchEvent(new Event("change", { bubbles: true }));
    let deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      if (current.concepts?.ids?.battlefield === "duel") break;
      await sleep(100);
    }
    const duelState = await (await fetch("/api/state", { cache: "no-store" })).json();
    if (duelState.concepts?.ids?.battlefield !== "duel" ||
        duelState.preparation?.view?.maxUnitsPerSide !== 1 ||
        duelState.preparation?.view?.battlefield?.positions?.length !== 2) {
      throw new Error("The 1v1 flow did not use the true one-position-per-side duel battlefield: " + JSON.stringify({
        concepts: duelState.concepts?.ids,
        maxUnitsPerSide: duelState.preparation?.view?.maxUnitsPerSide,
        positions: duelState.preparation?.view?.battlefield?.positions?.length
      }));
    }
    const tempoCard = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("tempo"));
    const tempoSelect = tempoCard?.querySelector("select");
    if (!tempoSelect || ![...tempoSelect.options].some(option => option.value === "deterministic")) {
      throw new Error("Deterministic tempo concept is unavailable for the 1v1 test.");
    }
    tempoSelect.value = "deterministic";
    tempoSelect.dispatchEvent(new Event("change", { bubbles: true }));
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      if (current.concepts?.ids?.tempo === "deterministic") break;
      await sleep(100);
    }

    clickTopTab("部署与阵位");
    await sleep(500);
    let formationSlot = document.querySelector(".formation-slot");
    let formationSelect = formationSlot?.querySelector("select");
    if (!formationSelect) throw new Error("Player 0 formation selector disappeared after selecting the 1v1 battlefield.");
    const p0BeforeFormation = await (await fetch("/api/state")).json();
    const currentP0Cell = p0BeforeFormation.preparation?.view?.draftSlots?.[0]?.cell;
    let p0Option = [...formationSelect.options].find(option => option.value && !option.disabled && Number(option.value) === 3)
      ?? [...formationSelect.options].find(option => option.value && !option.disabled && Number(option.value) === currentP0Cell)
      ?? [...formationSelect.options].find(option => option.value && !option.disabled);
    if (!p0Option) throw new Error("Player 0 has no legal position on the selected battlefield.");
    const p0Cell = Number(p0Option.value);
    if (Number(currentP0Cell) !== p0Cell) {
      formationSelect.value = p0Option.value;
      formationSelect.dispatchEvent(new Event("change", { bubbles: true }));
      await sleep(250);
      const p0Save = [...document.querySelectorAll(".formation-slot button")].find(node => node.textContent.includes("保存此角色的战场位置"));
      if (!p0Save || p0Save.disabled) throw new Error("Player 0 position save is unavailable.");
      p0Save.click();
      deadline = Date.now() + 15000;
      while (Date.now() < deadline) {
        const current = await (await fetch("/api/state")).json();
        if (current.preparation?.view?.draftSlots?.[0]?.cell === p0Cell) break;
        await sleep(100);
      }
    }

    const p0Lock = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定") && node.textContent.includes("玩家一"));
    if (!p0Lock || p0Lock.disabled) throw new Error("Player 0 cannot lock the completed 1v1 roster.");
    p0Lock.click();
    deadline = Date.now() + 10000;
    let handoffText = "";
    let handoffState = null;
    while (Date.now() < deadline) {
      handoffState = await (await fetch("/api/state")).json();
      handoffText = document.querySelector("#prepRoot")?.textContent ?? "";
      if (handoffState.preparation?.view?.stage === "PreparingPlayer1" && handoffText.includes("请把设备交给玩家二")) break;
      await sleep(100);
    }
    await sleep(200);
    handoffText = document.querySelector("#prepRoot")?.textContent ?? "";
    if (handoffState?.preparation?.view?.stage !== "PreparingPlayer1" ||
        !handoffText.includes("请把设备交给玩家二")
        || handoffText.includes(${JSON.stringify(uniqueCharacterName)})) {
      throw new Error("Player 0 private composition was not hidden at the handoff boundary: " + JSON.stringify({ stage: handoffState?.preparation?.view?.stage, handoffText }));
    }
    const resume = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("我是玩家二") && node.textContent.includes("开始编成"));
    if (!resume) throw new Error("Player 1 handoff control is missing.");
    resume.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      if (current.preparation?.view?.stage === "PreparingPlayer1") break;
      await sleep(100);
    }
    await sleep(400);
    const p1Owner = await (await fetch("/api/state")).json();
    if (p1Owner.characterCollection?.owner !== "Player1") throw new Error("Player 1 did not receive an isolated character collection.");

    clickTopTab("我的角色个体库");
    await sleep(400);
    const p1State = await (await fetch("/api/state", { cache: "no-store" })).json();
    const p1Character = p1State.characterCollection?.characters?.find(item =>
      item.characterInstanceId === ${JSON.stringify(transferCandidate.id)}) ?? null;
    if (!p1Character) throw new Error("Player 1 did not receive the exact transferred character individual.");
    if (p1State.characterCollection?.owner !== "Player1" || p1Character.roleId !== ${JSON.stringify(transferCandidate.roleId)}) {
      throw new Error("Cross-seat transfer changed the owner or role prototype: " + JSON.stringify({ owner: p1State.characterCollection?.owner, character: p1Character }));
    }
    const receivedCard = [...document.querySelectorAll(".character-owned-card")]
      .find(node => node.textContent.includes(${JSON.stringify(transferCandidate.id)}));
    const transferBack = [...(receivedCard?.querySelectorAll("button") ?? [])]
      .find(node => node.textContent.includes("移交至玩家一"));
    if (!transferBack || !transferBack.disabled) {
      throw new Error("The receiving seat must not transfer the individual back after the source seat has locked.");
    }
    console.log("Player 1 received the same character instance " + p1Character.characterInstanceId + " without creating a replacement.");

    clickTopTab("个体与组成");
    clickSubTab("身份与原型");
    await sleep(500);
    const p1Card = slotCard();
    const p1CharacterSelect = visibleSelects(p1Card)[0];
    if (!p1CharacterSelect || ![...p1CharacterSelect.options].some(option => option.value === p1Character.characterInstanceId)) {
      throw new Error("Player 1 roster does not offer its own character individual.");
    }
    p1CharacterSelect.value = p1Character.characterInstanceId;
    p1CharacterSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(350);
    const p1SlotCard = slotCard();
    const p1SaveSlot = [...p1SlotCard.querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!p1SaveSlot) throw new Error("Player 1 slot save control is missing.");
    p1SaveSlot.click();
    deadline = Date.now() + 15000;
    let p1Slot = null;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      p1Slot = current.preparation?.view?.draftSlots?.[0] ?? null;
      if (p1Slot?.characterInstanceId === p1Character.characterInstanceId) break;
      await sleep(100);
    }
    if (p1Slot?.characterInstanceId !== p1Character.characterInstanceId) throw new Error("Player 1 character did not reach its own preparation projection.");

    clickTopTab("部署与阵位");
    await sleep(400);
    const p1FormationSlot = document.querySelector(".formation-slot");
    const p1FormationSelect = p1FormationSlot?.querySelector("select");
    const p1Position = p1FormationSelect && [...p1FormationSelect.options].find(option => option.value && !option.disabled);
    if (!p1Position) throw new Error("Player 1 has no legal battlefield position.");
    const p1Cell = Number(p1Position.value);
    p1FormationSelect.value = p1Position.value;
    p1FormationSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(250);
    const p1PositionSave = [...document.querySelectorAll(".formation-slot button")].find(node => node.textContent.includes("保存此角色的战场位置"));
    if (!p1PositionSave || p1PositionSave.disabled) throw new Error("Player 1 position save control is unavailable.");
    p1PositionSave.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      if (current.preparation?.view?.draftSlots?.[0]?.cell === p1Cell) break;
      await sleep(100);
    }
    let p1Lock = null;
    deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
      p1Lock = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定") && node.textContent.includes("玩家二"));
      if (p1Lock && !p1Lock.disabled) break;
      await sleep(100);
    }
    if (!p1Lock || p1Lock.disabled) {
      const latest = await (await fetch("/api/state")).json();
      throw new Error("Player 1 cannot lock the completed 1v1 roster: " + JSON.stringify({ slot: latest.preparation?.view?.draftSlots?.[0], stage: latest.preparation?.view?.stage, p1LockText: p1Lock?.textContent, p1LockDisabled: p1Lock?.disabled }));
    }
    p1Lock.click();
    deadline = Date.now() + 10000;
    let confirmHandoff = null;
    while (Date.now() < deadline) {
      confirmHandoff = [...document.querySelectorAll("#prepRoot button")]
        .find(node => node.textContent.includes("我是玩家一") && node.textContent.includes("确认公开阵容"));
      if (confirmHandoff) break;
      await sleep(100);
    }
    if (!confirmHandoff) throw new Error("The public roster was not handed back to the protocol's initial seat.");
    confirmHandoff.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      if (current.preparation?.view?.canStartBattle) break;
      await sleep(100);
    }
    const begin = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("开始真实战斗"));
    if (!begin || begin.disabled) throw new Error("The revealed 1v1 roster cannot begin battle.");
    begin.click();
    deadline = Date.now() + 20000;
    let battleState = null;
    while (Date.now() < deadline) {
      battleState = await (await fetch("/api/state")).json();
      if (battleState.view?.battle?.units?.length === 2) break;
      await sleep(100);
    }
    if (battleState?.view?.battle?.units?.length !== 2) throw new Error("The 1v1 roster did not compile into exactly two real units.");
    if (battleState.pendingSeat && battleState.pendingSeat !== battleState.activeSeat) {
      const handover = document.querySelector("#handoverBtn");
      if (!handover) throw new Error("Hot-seat handover control is missing for the pending 1v1 actor.");
      handover.click();
      deadline = Date.now() + 10000;
      while (Date.now() < deadline) {
        battleState = await (await fetch("/api/state")).json();
        if (battleState.pendingSeat === battleState.activeSeat) break;
        await sleep(100);
      }
    }
    if (battleState.pendingSeat && battleState.pendingSeat !== battleState.activeSeat) {
      throw new Error("1v1 pending actor seat could not be activated: " + JSON.stringify({ pendingSeat: battleState.pendingSeat, activeSeat: battleState.activeSeat }));
    }
    async function postBattleIntent(intent) {
      const response = await fetch("/api/intent", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(intent)
      });
      if (!response.ok) throw new Error("Battle intent returned HTTP " + response.status + ": " + await response.text());
      return response.json();
    }
    let armedCandidateState = null;
    for (let step = 0; step < 500; step++) {
      if (battleState.pendingSeat && battleState.pendingSeat !== battleState.activeSeat) {
        battleState = await (await fetch("/api/handoff", { method: "POST" })).json();
        continue;
      }
      const candidateIds = (battleState.availableActions ?? []).map(action => action.actionId);
      if (battleState.view?.battle?.pendingUnitId != null && candidateIds.includes("combat.attack")) {
        armedCandidateState = battleState;
        break;
      }
      if (battleState.awaitingHuman) {
        battleState = (await postBattleIntent({ kind: "SubmitPlan", plan: { steps: [] } })).state;
      } else {
        battleState = (await postBattleIntent({ kind: "AdvanceTick" })).state;
      }
    }
    if (!armedCandidateState) throw new Error("The standard ruleset never exposed combat.attack for an armed 1v1 actor: " + JSON.stringify({ status: battleState.view?.status, phase: battleState.view?.battle?.phase, pendingUnitId: battleState.view?.battle?.pendingUnitId, awaitingHuman: battleState.awaitingHuman, pendingSeat: battleState.pendingSeat, activeSeat: battleState.activeSeat, actions: battleState.availableActions, units: battleState.view?.battle?.units?.map(unit => ({ unitId: unit.unitId, side: unit.side, roleId: unit.roleId, currentWeaponId: unit.currentWeaponId, cell: unit.cell })) }));
    battleState = armedCandidateState;
    const sessionTranscript = await (await fetch("/api/session/export")).json();
    if (!(sessionTranscript.operations ?? []).some(operation =>
      operation.op === "collection.transfer"
      && operation.characterInstanceId === ${JSON.stringify(transferCandidate.id)}
      && operation.fromSeat === "Player0"
      && operation.toSeat === "Player1")) {
      throw new Error("Cross-seat transfer was not recorded in the started session transcript: " + JSON.stringify(sessionTranscript.operations));
    }
    const replayExport = await (await fetch("/api/replay")).json();
    if (!replayExport.context?.configurationDigest ||
        !replayExport.context.phaseTrace?.length ||
        !["PreparingPlayer0", "PreparingPlayer1", "Revealed", "Consumed"].every(stage => replayExport.context.preparationTrace?.includes(stage))) {
      throw new Error("Read-only replay did not preserve the real preparation and phase traces: " + JSON.stringify(replayExport.context));
    }
    const replayTab = document.querySelector('[data-battle-tab="replay"]');
    replayTab?.click();
    await sleep(250);
    const openReplay = document.querySelector("#openReadOnlyReplayBtn");
    if (!openReplay || openReplay.disabled) throw new Error("Read-only replay viewer is not available after preparation.");
    openReplay.click();
    await sleep(500);
    const replayDialogText = document.querySelector("#replayBody")?.textContent ?? "";
    if (!document.querySelector("#replayDialog")?.open ||
        !replayDialogText.includes("KernelCanonical 配置摘要 v6") ||
        !replayDialogText.includes("实际阶段轨迹") ||
        !replayDialogText.includes("实际准备轨迹")) {
      throw new Error("Read-only replay UI omitted configuration signatures or actual protocol/phase traces.");
    }
    const units = battleState.view.battle.units;
    return {
      battlefield: battleState.concepts?.ids?.battlefield,
      unitCount: units.length,
      player0Count: units.filter(unit => unit.side === "Player0").length,
      player1Count: units.filter(unit => unit.side === "Player1").length,
      cells: units.map(unit => unit.cell),
      p0CharacterId: ${JSON.stringify(createdCharacter.id)},
      p1CharacterId: p1Character.characterInstanceId,
      actionIds: (battleState.availableActions ?? []).map(action => action.actionId),
      phase: battleState.view.battle.phase,
      phaseGraphId: battleState.concepts?.ids?.phaseGraph
    };
  })()`);
  if (oneVsOne.battlefield !== "duel" || oneVsOne.unitCount !== 2 || oneVsOne.player0Count !== 1 || oneVsOne.player1Count !== 1) {
    throw new Error("Full 1v1 preparation did not compile one unit per seat: " + JSON.stringify(oneVsOne));
  }
  if (new Set(oneVsOne.cells).size !== 2 || oneVsOne.p0CharacterId === oneVsOne.p1CharacterId) {
    throw new Error("1v1 deployment positions or character individual identities are not independent: " + JSON.stringify(oneVsOne));
  }
  console.log("Full 1v1 browser flow passed: both seats created and deployed independent character individuals, locked, revealed, and compiled into a two-unit battle.");

  // ---- 13. Reuse persistent individuals in a second game and complete asymmetric 2v1. ----
  const twoVsOne = await evaluate(`(async () => {
    ${helpers}
    const p0FirstCharacterId = ${JSON.stringify(createdCharacter.id)};
    const p1CharacterId = ${JSON.stringify(oneVsOne.p1CharacterId)};
    if (document.querySelector("#replayDialog")?.open) {
      document.querySelector("#closeReplayDialogBtn")?.click();
      await sleep(150);
    }
    const replayTab = document.querySelector('[data-battle-tab="replay"]');
    if (!replayTab) throw new Error("Replay/session workspace tab is missing after the 1v1 battle.");
    replayTab.click();
    await sleep(250);
    const newGameButton = document.querySelector("#newGameBtn");
    if (!newGameButton || newGameButton.disabled) throw new Error("New-game control is unavailable after the 1v1 battle.");
    newGameButton.click();
    let deadline = Date.now() + 15000;
    let current = null;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      if (current.preparation?.view?.stage === "PreparingPlayer0") break;
      await sleep(100);
    }
    if (current?.preparation?.view?.stage !== "PreparingPlayer0") throw new Error("New-game control did not return to Player 0 preparation: " + JSON.stringify({ status: current?.status, preparation: current?.preparation, notice: current?.notice }));
    if (current?.characterCollection?.owner !== "Player0" ||
        !current.characterCollection.characters.some(item => item.characterInstanceId === p0FirstCharacterId)) {
      throw new Error("New game did not preserve the Player 0 character individual library.");
    }

    clickTopTab("环境与规则概念");
    await sleep(400);
    const battlefieldCard = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("battlefield"));
    const battlefieldSelect = battlefieldCard?.querySelector("select");
    if (!battlefieldSelect || ![...battlefieldSelect.options].some(option => option.value === "asymmetric")) {
      throw new Error("Asymmetric 2v1 battlefield concept is unavailable.");
    }
    battlefieldSelect.value = "asymmetric";
    battlefieldSelect.dispatchEvent(new Event("change", { bubbles: true }));
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      if (current.concepts?.ids?.battlefield === "asymmetric") break;
      await sleep(100);
    }
    if (current?.preparation?.view?.maxUnitsPerSide !== 2) {
      throw new Error("Asymmetric battlefield did not expose two Player 0 roster slots: " + JSON.stringify(current?.preparation?.view));
    }
    const tempoCard = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("tempo"));
    const tempoSelect = tempoCard?.querySelector("select");
    if (!tempoSelect || ![...tempoSelect.options].some(option => option.value === "deterministic")) {
      throw new Error("Deterministic tempo concept is unavailable for the 2v1 test.");
    }
    tempoSelect.value = "deterministic";
    tempoSelect.dispatchEvent(new Event("change", { bubbles: true }));
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      if (current.concepts?.ids?.tempo === "deterministic") break;
      await sleep(100);
    }

    clickTopTab("我的角色个体库");
    await sleep(400);
    const roleSelect = document.querySelector(".character-create-card select");
    const nameInput = document.querySelector(".character-create-card input");
    const createButton = [...document.querySelectorAll(".character-create-card button")].find(node => node.textContent.includes("创建并加入"));
    if (!roleSelect || !nameInput || !createButton) throw new Error("Player 0 second-character creation controls are missing.");
    const secondRole = [...roleSelect.options].find(option => option.value === "c11");
    if (!secondRole) throw new Error("Worldless combat-only role c11 is missing from the role prototype catalog.");
    roleSelect.value = secondRole.value;
    roleSelect.dispatchEvent(new Event("change", { bubbles: true }));
    await sleep(200);
    const updatedNameInput = document.querySelector(".character-create-card input");
    const updatedCreateButton = [...document.querySelectorAll(".character-create-card button")].find(node => node.textContent.includes("创建并加入"));
    const secondName = "browser player one second 2v1 " + Date.now();
    if (!updatedNameInput || !updatedCreateButton) throw new Error("Player 0 second-character form did not survive prototype selection.");
    updatedNameInput.value = secondName;
    updatedNameInput.dispatchEvent(new Event("input", { bubbles: true }));
    updatedCreateButton.click();
    let secondCharacter = null;
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      secondCharacter = current.characterCollection?.characters?.find(item => item.name === secondName) ?? null;
      if (secondCharacter) break;
      await sleep(100);
    }
    if (!secondCharacter || secondCharacter.roleId !== "c11") {
      throw new Error("Second Player 0 individual was not created from the worldless c11 prototype.");
    }

    async function saveRosterSlot(index, characterId) {
      clickTopTab("个体与组成");
      clickSubTab("身份与原型");
      await sleep(350);
      const card = [...document.querySelectorAll(".roster-slot")][index];
      if (!card) throw new Error("Roster slot " + index + " is missing.");
      const select = visibleSelects(card)[0];
      if (!select || ![...select.options].some(option => option.value === characterId)) {
        throw new Error("Roster slot " + index + " does not offer character individual " + characterId);
      }
      select.value = characterId;
      select.dispatchEvent(new Event("change", { bubbles: true }));
      await sleep(250);
      const updatedCard = [...document.querySelectorAll(".roster-slot")][index];
      const save = [...updatedCard.querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
      if (!save || save.disabled) throw new Error("Roster slot " + index + " cannot be saved.");
      save.click();
      const until = Date.now() + 15000;
      while (Date.now() < until) {
        const state = await (await fetch("/api/state")).json();
        if (state.preparation?.view?.draftSlots?.[index]?.characterInstanceId === characterId) return;
        await sleep(100);
      }
      throw new Error("Roster slot " + index + " did not persist character " + characterId);
    }

    await saveRosterSlot(0, secondCharacter.characterInstanceId);
    await saveRosterSlot(1, p0FirstCharacterId);
    current = await (await fetch("/api/state")).json();
    const migratedSlot = current.preparation?.view?.draftSlots?.[1];
    const migratedProfile = current.characterCollection?.characters?.find(item => item.characterInstanceId === p0FirstCharacterId);
    if (!migratedSlot || migratedSlot.characterInstanceId !== p0FirstCharacterId ||
        migratedSlot.roleId !== migratedProfile?.roleId ||
        current.characterCollection.characters.filter(item => item.characterInstanceId === p0FirstCharacterId).length !== 1) {
      throw new Error("Moving a persistent character individual to another roster slot changed or duplicated its identity: " + JSON.stringify({ migratedSlot, migratedProfile }));
    }
    console.log("Identity migration verified: the same character instance moved from its prior lineup slot to Player 0 slot 2 without recreating or changing its role template.");
    clickTopTab("个体与组成");
    clickSubTab("资源模块");
    await sleep(350);
    let worldlessCard = [...document.querySelectorAll(".roster-slot")][0];
    const editWorldless = [...worldlessCard.querySelectorAll("button")].find(node => node.textContent.trim() === "修改此槽位");
    if (!editWorldless) throw new Error("Worldless role does not expose its composition editor.");
    editWorldless.click();
    await sleep(300);
    worldlessCard = [...document.querySelectorAll(".roster-slot")][0];
    const worldlessResourceText = worldlessCard.textContent;
    const worldlessAdds = [...worldlessCard.querySelectorAll(".library-add")];
    if (!worldlessResourceText.includes("当前角色没有资源域") || worldlessAdds.length !== 2) {
      throw new Error("Worldless role must show independent producer/workbench configuration controls while identifying the absent runtime domain: " + worldlessResourceText);
    }
    for (const label of ["生产器", "工作台"]) {
      worldlessCard = [...document.querySelectorAll(".roster-slot")][0];
      const section = [...worldlessCard.querySelectorAll(".loadout-section")]
        .find(item => item.querySelector(".loadout-head b")?.textContent.startsWith(label));
      const add = section?.querySelector(".library-add");
      const select = add?.querySelector("select");
      const action = add?.querySelector("button");
      if (!select?.options.length || !action || action.disabled) {
        throw new Error("Worldless role cannot add an independent " + label + " module from its library.");
      }
      select.selectedIndex = 0;
      action.click();
      await sleep(150);
    }
    worldlessCard = [...document.querySelectorAll(".roster-slot")][0];
    const producerSectionForIdentity = [...worldlessCard.querySelectorAll(".loadout-section")]
      .find(item => item.querySelector(".loadout-head b")?.textContent.startsWith("生产器"));
    const producerRowForIdentity = producerSectionForIdentity?.querySelector(".loadout-item");
    const oldProducerKey = producerRowForIdentity?.querySelector("strong")?.textContent.replace(/^实例 /, "");
    const deleteProducer = [...(producerRowForIdentity?.querySelectorAll("button") ?? [])]
      .find(node => node.textContent.trim() === "删除此生产器");
    if (!oldProducerKey || !deleteProducer) throw new Error("Could not locate the configured producer instance identity.");
    deleteProducer.click();
    await sleep(150);
    worldlessCard = [...document.querySelectorAll(".roster-slot")][0];
    const producerAdd = [...worldlessCard.querySelectorAll(".loadout-section")]
      .find(item => item.querySelector(".loadout-head b")?.textContent.startsWith("生产器"))
      ?.querySelector(".library-add");
    const producerSelect = producerAdd?.querySelector("select");
    const producerAddButton = producerAdd?.querySelector("button");
    if (!producerSelect?.options.length || !producerAddButton) throw new Error("Could not recreate a producer after deleting its previous instance.");
    producerSelect.selectedIndex = 0;
    producerAddButton.click();
    await sleep(150);
    worldlessCard = [...document.querySelectorAll(".roster-slot")][0];
    const newProducerKey = [...worldlessCard.querySelectorAll(".loadout-section")]
      .find(item => item.querySelector(".loadout-head b")?.textContent.startsWith("生产器"))
      ?.querySelector(".loadout-item strong")?.textContent.replace(/^实例 /, "");
    if (!newProducerKey || newProducerKey === oldProducerKey) {
      throw new Error("A deleted producer instance key was reused for a new module instance.");
    }
    const saveWorldlessModules = [...worldlessCard.querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!saveWorldlessModules || saveWorldlessModules.disabled) {
      throw new Error("Worldless role's independent resource-module composition cannot be saved.");
    }
    saveWorldlessModules.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      const saved = current.preparation?.view?.draftSlots?.[0];
      if ((saved?.producers ?? []).length === 1 && (saved?.workbenches ?? []).length === 1) break;
      await sleep(100);
    }
    const worldlessSaved = current?.preparation?.view?.draftSlots?.[0];
    if ((worldlessSaved?.producers ?? []).length !== 1 || (worldlessSaved?.workbenches ?? []).length !== 1) {
      throw new Error("Worldless role's producer/workbench instances did not persist independently: " + JSON.stringify(worldlessSaved));
    }

    // A resource-enabled role may also legally have empty producer and workbench compositions.
    let resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    const editResourceRole = [...resourceCard.querySelectorAll("button")].find(node => node.textContent.trim() === "修改此槽位");
    if (!editResourceRole) throw new Error("Resource-enabled role does not expose its composition editor.");
    editResourceRole.click();
    await sleep(300);
    resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    let producerSection = [...resourceCard.querySelectorAll(".loadout-section")]
      .find(section => section.querySelector(".loadout-head b")?.textContent.startsWith("生产器"));
    let clearProducers = [...(producerSection?.querySelectorAll("button") ?? [])].find(node => node.textContent.trim() === "清空");
    if (!clearProducers) throw new Error("Resource-enabled character does not expose the producer clear operation.");
    clearProducers.click();
    await sleep(200);
    resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    let workbenchSection = [...resourceCard.querySelectorAll(".loadout-section")]
      .find(section => section.querySelector(".loadout-head b")?.textContent.startsWith("工作台"));
    const clearWorkbenches = [...(workbenchSection?.querySelectorAll("button") ?? [])].find(node => node.textContent.trim() === "清空");
    if (!clearWorkbenches) throw new Error("Resource-enabled character does not expose the workbench clear operation.");
    clearWorkbenches.click();
    await sleep(200);
    resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    const emptyResourceText = resourceCard.textContent;
    if (!emptyResourceText.includes("无生产器模块") || !emptyResourceText.includes("无工作台模块")) {
      throw new Error("Empty producer/workbench compositions are not presented as legal absence states: " + emptyResourceText);
    }
    const saveEmptyResources = [...resourceCard.querySelectorAll("button")].find(node => node.textContent.trim() === "保存此槽位");
    if (!saveEmptyResources || saveEmptyResources.disabled) throw new Error("Empty resource composition cannot be saved.");
    saveEmptyResources.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      const saved = current.preparation?.view?.draftSlots?.[1];
      if (saved && (saved.producers ?? []).length === 0 && (saved.workbenches ?? []).length === 0) break;
      await sleep(100);
    }
    const emptyResourceSlot = current?.preparation?.view?.draftSlots?.[1];
    if (!emptyResourceSlot || (emptyResourceSlot.producers ?? []).length !== 0 || (emptyResourceSlot.workbenches ?? []).length !== 0) {
      throw new Error("Empty producer/workbench composition did not persist in the preparation projection: " + JSON.stringify(emptyResourceSlot));
    }
    await sleep(500);
    console.log("Resource composition verified: worldless roles can persist independent producer/workbench instances without a resource domain; resource-enabled roles can also save empty module compositions.");

    // Empty order composition is valid for an owned skill instance, even when the character remains deployed.
    resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    const reopenSkillEditor = [...resourceCard.querySelectorAll("button")].find(node => node.textContent.trim() === "修改此槽位");
    if (!reopenSkillEditor) throw new Error("Resource-enabled role cannot reopen its skill composition editor.");
    reopenSkillEditor.click();
    await sleep(300);
    clickSubTab("技能与订单");
    await sleep(350);
    resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    let emptyOrderSkill = [...resourceCard.querySelectorAll(".loadout-item[data-skill-instance-id]")][0];
    if (!emptyOrderSkill) throw new Error("No owned skill instance was available for the empty-order test.");
    const emptyOrderSkillId = emptyOrderSkill.dataset.skillInstanceId;
    if (!emptyOrderSkill.querySelector(".skill-order-card")) {
      const addOrder = [...emptyOrderSkill.querySelectorAll("button")].find(node => node.textContent.includes("添加订单实例"));
      if (!addOrder) throw new Error("Owned skill instance does not expose the add-order operation.");
      addOrder.click();
      await sleep(350);
      resourceCard = [...document.querySelectorAll(".roster-slot")][1];
      emptyOrderSkill = [...resourceCard.querySelectorAll(".loadout-item[data-skill-instance-id]")]
        .find(card => card.dataset.skillInstanceId === emptyOrderSkillId);
      if (!emptyOrderSkill?.querySelector(".skill-order-card")) {
        throw new Error("A new order instance could not be created for the empty-order lifecycle test.");
      }
    }
    let deletedOrderCount = 0;
    while (deletedOrderCount < 12) {
      resourceCard = [...document.querySelectorAll(".roster-slot")][1];
      emptyOrderSkill = [...resourceCard.querySelectorAll(".loadout-item[data-skill-instance-id]")]
        .find(card => card.dataset.skillInstanceId === emptyOrderSkillId);
      const deleteOrder = [...(emptyOrderSkill?.querySelectorAll("button") ?? [])].find(node => node.textContent.trim() === "删除订单");
      if (!deleteOrder) break;
      deleteOrder.click();
      deletedOrderCount++;
      await sleep(300);
    }
    resourceCard = [...document.querySelectorAll(".roster-slot")][1];
    emptyOrderSkill = [...resourceCard.querySelectorAll(".loadout-item[data-skill-instance-id]")]
      .find(card => card.dataset.skillInstanceId === emptyOrderSkillId);
    if (!emptyOrderSkill?.textContent.includes("订单槽为空：尚未配置订单，技能当前不会触发。")) {
      throw new Error("An owned skill instance with no orders is not shown as a legal empty order slot.");
    }
    current = await (await fetch("/api/state")).json();
    const seatInventory = current.preparation?.view?.skillInventory;
    const persistedEmptyOrderSkill = seatInventory?.instances?.find(item => item.instanceId === emptyOrderSkillId);
    if (!persistedEmptyOrderSkill || (persistedEmptyOrderSkill.orders ?? []).length !== 0) {
      throw new Error("Empty order configuration did not persist in the owned skill library: " + JSON.stringify(persistedEmptyOrderSkill));
    }
    console.log("Empty order slot verified: the skill instance remains owned and visible while its order list is genuinely empty.");

    // Skill ownership is seat-wide. The same instance remains in the inventory while its
    // composition installation is independently managed by character/weapon slots.
    const transferControls = [...emptyOrderSkill.querySelectorAll("button")]
      .filter(node => node.textContent.trim() === "转移卷轴");
    if (transferControls.length) throw new Error("Seat-owned skill inventory must not expose obsolete character-to-character transfer controls.");
    current = await (await fetch("/api/state", { cache: "no-store" })).json();
    const seatOwnedScroll = current.preparation?.view?.skillInventory?.instances
      ?.find(item => item.instanceId === emptyOrderSkillId);
    if (!seatOwnedScroll || (seatOwnedScroll.orders ?? []).length !== 0) {
      throw new Error("Seat-owned skill inventory did not preserve the same empty-order instance: " + JSON.stringify(seatOwnedScroll));
    }
    console.log("Seat-owned skill inventory verified: skill identity and orders are independent of the character composition host.");

    // The newly created individual is unarmed and is deliberately assigned to P0 slot 0.
    // Switch to the no-unarmed ruleset so the first pending actor has no attack candidate.
    clickTopTab("环境与规则概念");
    await sleep(350);
    const ruleCard = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("ruleSet"));
    const ruleSelect = ruleCard?.querySelector("select");
    if (!ruleSelect || ![...ruleSelect.options].some(option => option.value === "no-unarmed")) {
      throw new Error("No-unarmed ruleset concept is unavailable for the action-candidate test.");
    }
    ruleSelect.value = "no-unarmed";
    ruleSelect.dispatchEvent(new Event("change", { bubbles: true }));
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      if (current.concepts?.ids?.ruleSet === "no-unarmed") break;
      await sleep(100);
    }
    if (current?.concepts?.ids?.ruleSet !== "no-unarmed") throw new Error("No-unarmed ruleset selection did not persist.");
    let phaseSelect = null;
    deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
      const currentRuleCard = [...document.querySelectorAll(".concept-card")]
        .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("ruleSet"));
      const phaseCard = [...document.querySelectorAll(".concept-card")]
        .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("phaseGraph"));
      const candidate = phaseCard?.querySelector("select");
      const renderedRuleSet = currentRuleCard?.querySelector(".concept-card-head .badge")?.textContent?.trim();
      if (renderedRuleSet === "no-unarmed" && candidate && !candidate.disabled) {
        phaseSelect = candidate;
        break;
      }
      await sleep(100);
    }
    if (!phaseSelect || ![...phaseSelect.options].some(option => option.value === "duel-flow")) {
      throw new Error("Custom duel-flow phase graph is unavailable or still busy in the concept selector.");
    }
    phaseSelect.value = "duel-flow";
    phaseSelect.dispatchEvent(new Event("change", { bubbles: true }));
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state", { cache: "no-store" })).json();
      if (current.concepts?.ids?.phaseGraph === "duel-flow") break;
      await sleep(100);
    }
    if (current?.concepts?.ids?.phaseGraph !== "duel-flow") {
      throw new Error("Custom phase graph selection did not persist: " + JSON.stringify({
        concepts: current?.concepts?.ids,
        preparationRevision: current?.preparation?.view?.revision,
        notice: document.querySelector("#prepNotice")?.textContent
      }));
    }
    const protocolCard = [...document.querySelectorAll(".concept-card")]
      .find(card => card.querySelector(".concept-card-head strong")?.textContent.includes("protocol"));
    const protocolSelect = protocolCard?.querySelector("select");
    if (!protocolSelect || ![...protocolSelect.options].some(option => option.value === "player-two-first")) {
      throw new Error("Alternate player-two-first preparation protocol is missing from the browser concept selector.");
    }

    async function savePosition(index) {
      clickTopTab("部署与阵位");
      await sleep(350);
      const stateBefore = await (await fetch("/api/state")).json();
      const currentCell = stateBefore.preparation?.view?.draftSlots?.[index]?.cell;
      const card = [...document.querySelectorAll(".formation-slot")][index];
      if (!card) throw new Error("Formation slot " + index + " is missing for asymmetric deployment.");
      const select = card.querySelector("select");
      const battlefieldId = stateBefore.concepts?.ids?.battlefield;
      const actingSeat = stateBefore.preparation?.view?.actingSeat;
      const preferredCell = battlefieldId === "duo"
        ? (actingSeat === "Player1" ? 4 : (index === 0 ? 3 : 2))
        : (actingSeat === "Player1" ? 3 : (index === 0 ? 2 : 1));
      const option = select && ([...select.options].find(item => item.value && !item.disabled && Number(item.value) === preferredCell)
        ?? [...select.options].find(item => item.value && !item.disabled && Number(item.value) === Number(currentCell))
        ?? [...select.options].find(item => item.value && !item.disabled));
      if (!option) throw new Error("No free battlefield position is available for roster slot " + index);
      const cell = Number(option.value);
      if (Number(currentCell) !== cell) {
        select.value = option.value;
        select.dispatchEvent(new Event("change", { bubbles: true }));
        await sleep(250);
        const updatedCard = [...document.querySelectorAll(".formation-slot")][index];
        const save = [...updatedCard.querySelectorAll("button")].find(node => node.textContent.includes("保存此角色的战场位置"));
        if (!save || save.disabled) throw new Error("Position save is unavailable for roster slot " + index);
        save.click();
        const until = Date.now() + 15000;
        while (Date.now() < until) {
          const state = await (await fetch("/api/state")).json();
          if (state.preparation?.view?.draftSlots?.[index]?.cell === cell) return cell;
          await sleep(100);
        }
        throw new Error("Position did not persist for roster slot " + index);
      }
      return cell;
    }

    const p0Cells = [await savePosition(0), await savePosition(1)];
    if (new Set(p0Cells).size !== 2) throw new Error("Player 0 did not occupy two independent asymmetric positions.");
    let p0Lock = null;
    deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
      p0Lock = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定") && node.textContent.includes("玩家一"));
      if (p0Lock && !p0Lock.disabled) break;
      await sleep(100);
    }
    if (!p0Lock || p0Lock.disabled) throw new Error("Player 0 cannot lock the completed two-unit roster: " + document.querySelector("#prepRoot")?.textContent?.slice(-900));
    p0Lock.click();
    await sleep(400);
    const resume = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("我是玩家二") && node.textContent.includes("开始编成"));
    if (!resume) throw new Error("Player 1 handoff control is missing after the two-unit roster.");
    resume.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      if (current.preparation?.view?.stage === "PreparingPlayer1") break;
      await sleep(100);
    }
    if (current?.characterCollection?.owner !== "Player1" ||
        !current.characterCollection.characters.some(item => item.characterInstanceId === p1CharacterId)) {
      throw new Error("Player 1's persistent character individual was not restored in its own seat.");
    }

    await saveRosterSlot(0, p1CharacterId);
    const p1Cell = await savePosition(0);
    let p1Lock = null;
    deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
      p1Lock = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定") && node.textContent.includes("玩家二"));
      if (p1Lock && !p1Lock.disabled) break;
      await sleep(100);
    }
    if (!p1Lock || p1Lock.disabled) throw new Error("Player 1 cannot lock the one-unit asymmetric roster: " + document.querySelector("#prepRoot")?.textContent?.slice(-900));
    p1Lock.click();
    deadline = Date.now() + 10000;
    let confirmHandoff = null;
    while (Date.now() < deadline) {
      confirmHandoff = [...document.querySelectorAll("#prepRoot button")]
        .find(node => node.textContent.includes("我是玩家一") && node.textContent.includes("确认公开阵容"));
      if (confirmHandoff) break;
      await sleep(100);
    }
    if (!confirmHandoff) throw new Error("The asymmetric public roster was not handed back to the protocol's initial seat.");
    confirmHandoff.click();
    deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      current = await (await fetch("/api/state")).json();
      if (current.preparation?.view?.canStartBattle) break;
      await sleep(100);
    }
    let begin = null;
    deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
      begin = [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("开始真实战斗"));
      if (begin && !begin.disabled) break;
      await sleep(100);
    }
    if (!begin || begin.disabled) throw new Error("The asymmetric 2v1 roster cannot begin battle: " + document.querySelector("#prepRoot")?.textContent?.slice(-900));
    begin.click();
    deadline = Date.now() + 20000;
    let battleState = null;
    while (Date.now() < deadline) {
      battleState = await (await fetch("/api/state")).json();
      if (battleState.view?.battle?.units?.length === 3) break;
      await sleep(100);
    }
    if (battleState?.view?.battle?.units?.length !== 3) throw new Error("The asymmetric 2v1 roster did not compile into exactly three real units.");
    if (battleState.concepts?.ids?.phaseGraph !== "duel-flow" || battleState.view.battle.phase !== "duel") {
      throw new Error("Custom phase graph did not flow through to the live MatchSnapshot phase id: " + JSON.stringify({ concepts: battleState.concepts, phase: battleState.view.battle.phase }));
    }
    let phasePillText = "";
    deadline = Date.now() + 5000;
    while (Date.now() < deadline) {
      phasePillText = document.querySelector("#phasePill")?.textContent ?? "";
      if (phasePillText.includes("duel")) break;
      await sleep(100);
    }
    if (!phasePillText.includes("duel")) {
      throw new Error("Battle phase label did not fall back to the custom MatchSnapshot phase id after the battle UI rendered: " + phasePillText);
    }
    const phaseReplay = await (await fetch("/api/replay")).json();
    if (phaseReplay.context?.phaseGraphId !== "duel-flow" ||
        !phaseReplay.context.phaseNodes?.some(node => node.id === "duel" && node.name === "对决")) {
      throw new Error("Read-only replay did not retain the custom phase graph and its node labels: " + JSON.stringify(phaseReplay.context));
    }
    if (battleState.pendingSeat && battleState.pendingSeat !== battleState.activeSeat) {
      const handover = document.querySelector("#handoverBtn");
      if (!handover) throw new Error("Hot-seat handover control is missing for the pending 2v1 actor.");
      handover.click();
      deadline = Date.now() + 10000;
      while (Date.now() < deadline) {
        battleState = await (await fetch("/api/state")).json();
        if (battleState.pendingSeat === battleState.activeSeat) break;
        await sleep(100);
      }
    }
    if (battleState.pendingSeat && battleState.pendingSeat !== battleState.activeSeat) {
      throw new Error("2v1 pending actor seat could not be activated: " + JSON.stringify({ pendingSeat: battleState.pendingSeat, activeSeat: battleState.activeSeat }));
    }
    async function postBattleIntent(intent) {
      const response = await fetch("/api/intent", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(intent)
      });
      if (!response.ok) throw new Error("Battle intent returned HTTP " + response.status + ": " + await response.text());
      return response.json();
    }
    const unarmedUnit = battleState.view.battle.units.find(unit =>
      unit.side === "Player0" && unit.roleId === secondCharacter.roleId && !unit.currentWeaponId);
    if (!unarmedUnit) throw new Error("The first Player 0 roster individual is not represented as an unarmed battle unit.");
    let unarmedCandidateState = null;
    for (let step = 0; step < 500; step++) {
      if (battleState.pendingSeat && battleState.pendingSeat !== battleState.activeSeat) {
        battleState = await (await fetch("/api/handoff", { method: "POST" })).json();
        continue;
      }
      if (battleState.view?.battle?.pendingUnitId === unarmedUnit.unitId) {
        unarmedCandidateState = battleState;
        break;
      }
      if (battleState.awaitingHuman) {
        battleState = (await postBattleIntent({ kind: "SubmitPlan", plan: { steps: [] } })).state;
      } else {
        battleState = (await postBattleIntent({ kind: "AdvanceTick" })).state;
      }
    }
    if (!unarmedCandidateState) throw new Error("The unarmed Player 0 individual never reached its authoritative action-candidate turn.");
    battleState = unarmedCandidateState;
    const units = battleState.view.battle.units;
    return {
      battlefield: battleState.concepts?.ids?.battlefield,
      unitCount: units.length,
      player0Count: units.filter(unit => unit.side === "Player0").length,
      player1Count: units.filter(unit => unit.side === "Player1").length,
      cells: units.map(unit => unit.cell),
      p0CharacterIds: [secondCharacter.characterInstanceId, p0FirstCharacterId],
      p1CharacterId,
      actionIds: (battleState.availableActions ?? []).map(action => action.actionId),
      phase: battleState.view.battle.phase,
      phaseGraphId: battleState.concepts?.ids?.phaseGraph
    };
  })()`);
  if (twoVsOne.phaseGraphId !== "duel-flow" || twoVsOne.phase !== "duel") {
    throw new Error("Custom phase ID was not retained by the 2v1 battle: " + JSON.stringify(twoVsOne));
  }
  if (twoVsOne.battlefield !== "asymmetric" || twoVsOne.unitCount !== 3 || twoVsOne.player0Count !== 2 || twoVsOne.player1Count !== 1) {
    throw new Error("Full asymmetric 2v1 preparation did not compile a 2:1 roster: " + JSON.stringify(twoVsOne));
  }
  if (!oneVsOne.actionIds.includes("combat.attack") || twoVsOne.actionIds.includes("combat.attack")) {
    throw new Error("Rule concept did not change the authoritative attack candidate set for an unarmed actor: 1v1=" + JSON.stringify(oneVsOne.actionIds) + ", 2v1=" + JSON.stringify(twoVsOne.actionIds));
  }
  if (new Set(twoVsOne.cells).size !== 3 || new Set(twoVsOne.p0CharacterIds).size !== 2 ||
      twoVsOne.p0CharacterIds.includes(twoVsOne.p1CharacterId)) {
    throw new Error("Asymmetric 2v1 positions or character identities are not independent: " + JSON.stringify(twoVsOne));
  }
  console.log("Full asymmetric 2v1 browser flow passed: two Player 0 individuals and one Player 1 individual were independently deployed, locked, revealed, and compiled.");


  console.log("Preparation browser E2E passed: concept replacement, persistent character individual, layered identity/prototype, legal unarmed state, weapon/resource/skill composition, formation-gated lock and independent battlefield deployment.");
} finally { socket.close(); }
