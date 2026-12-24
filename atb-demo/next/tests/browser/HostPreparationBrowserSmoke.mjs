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
  const item = pending.get(message.id); clearTimeout(item.timer); pending.delete(message.id);
  if (message.error) item.reject(new Error(message.error.message)); else item.resolve(message);
});
function send(method, params = {}) {
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { pending.delete(id); reject(new Error("DevTools timed out: " + method)); }, 30000);
    pending.set(id, { resolve, reject, timer }); socket.send(JSON.stringify({ id, method, params }));
  });
}
async function evaluate(expression) {
  const response = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
  if (response.result.exceptionDetails) throw new Error(response.result.exceptionDetails.text || "Browser evaluation failed.");
  return response.result.result.value;
}
try {
  await send("Page.enable"); await send("Runtime.enable"); await send("Page.navigate", { url: baseUrl + "/" });
  const boot = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const tabs = [...document.querySelectorAll(".prep-workbench-tab")].map(node => node.textContent.trim());
      const roleSelect = document.querySelector(".roster-slot select");
      if (tabs.length === 6 && roleSelect && document.querySelector("#prepRoot .roster-slot")) return { tabs, roleOptions: [...roleSelect.options].filter(option => option.value).length };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { tabs: [...document.querySelectorAll(".prep-workbench-tab")].map(node => node.textContent.trim()), roleOptions: 0 };
  })()`);
  const expectedTabs = ["我的角色队伍", "本场上场安排", "战场布阵", "武器配置", "资源系统", "技能与订单"];
  if (JSON.stringify(boot.tabs) !== JSON.stringify(expectedTabs) || !boot.roleOptions) throw new Error("Preparation navigation or role catalog missing: " + JSON.stringify(boot));

  await evaluate(`(() => { [...document.querySelectorAll(".prep-workbench-tab")].find(node => node.textContent.trim() === "我的角色队伍").click(); return true; })()`);
  const uniqueCharacterName = "browser owned individual " + Date.now();
  const createdCharacter = await evaluate(`(async () => {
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
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    throw new Error("New character individual was not persisted by the Host.");
  })()`);
  if (!createdCharacter.id || createdCharacter.owner !== "Player0") throw new Error("Character creation returned an invalid owner or identity: " + JSON.stringify(createdCharacter));
  await evaluate(`(async () => {
    [...document.querySelectorAll(".prep-workbench-tab")].find(node => node.textContent.trim() === "本场上场安排").click();
    const deadline = Date.now() + 10000;
    while (Date.now() < deadline) {
      const select = document.querySelector(".roster-slot select");
      if (select && [...select.options].some(option => option.value === ${JSON.stringify(createdCharacter.id)})) return true;
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    throw new Error("New character was not rendered as a selectable roster individual.");
  })()`);
  const roleChosen = await evaluate(`(() => {
    const select = document.querySelector(".roster-slot select");
    const option = [...select.options].find(item => item.value === ${JSON.stringify(createdCharacter.id)} && !item.disabled);
    if (!option) throw new Error("Newly created owned character is not selectable for the match roster.");
    select.value = option.value; select.dispatchEvent(new Event("change", { bubbles: true }));
    return { characterInstanceId: option.value, roleId: ${JSON.stringify(createdCharacter.roleId)} };
  })()`);
  await evaluate(`(() => { [...document.querySelectorAll(".prep-workbench-tab")].find(node => node.textContent.trim() === "武器配置").click(); return true; })()`);
  const currentWeapon = await evaluate(`(() => {
    const selects = [...document.querySelector(".roster-slot").querySelectorAll(".prep-tab-fields:not([hidden]) select")];
    if (selects.length !== 2) throw new Error("Current/reserve weapon selectors missing.");
    const option = [...selects[0].options].find(item => item.value && !item.disabled);
    if (!option) throw new Error("No eligible current weapon.");
    selects[0].value = option.value; selects[0].dispatchEvent(new Event("change", { bubbles: true })); return option.value;
  })()`);
  const reserveWeapon = await evaluate(`(() => {
    const selects = [...document.querySelector(".roster-slot").querySelectorAll(".prep-tab-fields:not([hidden]) select")];
    const option = [...selects[1].options].find(item => item.value && !item.disabled);
    if (!option) throw new Error("No distinct reserve weapon.");
    selects[1].value = option.value; selects[1].dispatchEvent(new Event("change", { bubbles: true })); return option.value;
  })()`);
  await evaluate(`(() => { [...document.querySelectorAll(".prep-workbench-tab")].find(node => node.textContent.trim() === "资源系统").click(); return true; })()`);
  const resources = await evaluate(`(() => [...document.querySelectorAll(".loadout-section")].filter(node => !node.hidden).length)`);
  if (resources < 2) throw new Error("Producer/workbench editor not visible: " + resources);
  await evaluate(`(() => { [...document.querySelectorAll(".prep-workbench-tab")].find(node => node.textContent.trim() === "技能与订单").click(); return true; })()`);
  const skills = await evaluate(`(async () => {
    const sections = [...document.querySelectorAll(".loadout-section")].filter(node => !node.hidden);
    const hostState = await (await fetch("/api/state")).json();
    const inventory = hostState.preparation?.view?.skillInventory ?? [];
    const groups = sections[0] ? [...sections[0].querySelectorAll(".loadout-item")] : [];
    const weaponGroup = groups[1];
    const weaponSelect = weaponGroup?.querySelector("select");
    const weaponSkill = inventory.find(item => item.kind === "Weapon");
    if (!weaponSkill || !weaponSelect) return { sections: sections.length, inventory: inventory.length, selectedSkillId: null };
    const option = [...weaponSelect.options].find(item => item.value === weaponSkill.instanceId && !item.disabled);
    if (option) {
      weaponSelect.value = option.value;
      weaponSelect.dispatchEvent(new Event("change", { bubbles: true }));
    }
    const selectedSkillId = weaponSelect.value;
    const skillCard = [...sections[0].querySelectorAll("[data-skill-instance-id]")].find(node => node.dataset.skillInstanceId === selectedSkillId);
    const levelInput = skillCard?.querySelector('input[type="number"]');
    const profileEditor = skillCard?.querySelector(".skill-effect-profile-editor");
    const cardText = skillCard?.textContent ?? "";
    const skillDefinition = (hostState.preparation?.skills ?? []).find(item => item.id === weaponSkill.definitionId);
    const projectedDefinition = weaponSkill.definition ?? skillDefinition;
    const tierThresholdsVisible = /Lv\\.\\d+/.test(cardText) && /(Jar|罐)/.test(cardText);
    return {
      sections: sections.length,
      inventory: inventory.length,
      selectedSkillId,
      skillCardFound: !!skillCard,
      cardText: cardText.slice(0, 500),
      definitionFound: !!projectedDefinition,
      definitionId: weaponSkill.definitionId,
      definitionTierCount: projectedDefinition?.powerTiers?.length ?? -1,
      manualLevelControl: !!levelInput,
      manualEffectProfileEditor: !!profileEditor,
      tierThresholdsVisible,
      weaponGroupCount: groups.length
    };
  })()`);
  if (skills.sections !== 1 || skills.inventory < 1 || !skills.selectedSkillId || skills.weaponGroupCount < 3
      || skills.manualLevelControl || skills.manualEffectProfileEditor || !skills.tierThresholdsVisible)
    throw new Error("Public skill inventory or automatic Jar-level presentation is incorrect: " + JSON.stringify(skills));
  await evaluate(`(() => { const save = [...document.querySelectorAll(".roster-slot button")].find(node => node.textContent.trim() === "保存此槽位"); if (!save) throw new Error("Save slot control missing."); save.click(); return true; })()`);
  const saved = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      const slot = current.preparation?.view?.draftSlots?.[0];
      if (slot?.roleId) return {
        characterInstanceId: slot.characterInstanceId,
        roleId: slot.roleId,
        currentWeaponId: slot.currentWeaponId,
        reserveWeaponId: slot.reserveWeaponId,
        savedLoadout: current.characterCollection?.characters?.find(item => item.characterInstanceId === slot.characterInstanceId)?.loadout ?? null,
        currentWeaponSkillInstanceIds: slot.currentWeaponSkillInstanceIds ?? [],
        revision: current.preparation.view.revision
      };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return null;
  })()`);
  if (!saved || saved.characterInstanceId !== roleChosen.characterInstanceId || saved.roleId !== roleChosen.roleId || saved.currentWeaponId !== currentWeapon || saved.reserveWeaponId !== reserveWeapon || saved.currentWeaponId === saved.reserveWeaponId || !saved.currentWeaponSkillInstanceIds.includes(skills.selectedSkillId) || saved.savedLoadout?.characterInstanceId !== roleChosen.characterInstanceId || saved.savedLoadout?.currentWeaponId !== currentWeapon)
    throw new Error("Configuration did not persist to Host: " + JSON.stringify({ saved, roleChosen, currentWeapon, reserveWeapon, selectedSkillId: skills.selectedSkillId }));
  const lockBeforeFormation = await evaluate(`(() => [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定玩家一阵容"))?.disabled ?? null)()`);
  if (lockBeforeFormation !== true) throw new Error("A character team must not lock before every character receives a battlefield position.");

  await evaluate(`(() => { [...document.querySelectorAll(".prep-workbench-tab")].find(node => node.textContent.trim() === "战场布阵").click(); return true; })()`);
  const formationChoice = await evaluate(`(async () => {
    const deadline = Date.now() + 5000;
    while (Date.now() < deadline) {
      const slot = document.querySelector(".formation-slot");
      const select = slot?.querySelector("select");
      if (select) {
        const currentCell = select.value;
        const option = [...select.options].find(item => item.value && item.value !== currentCell);
        if (!option) return { error: "No alternate battlefield position available.", currentCell, options: [...select.options].map(item => item.value) };
        select.value = option.value; select.dispatchEvent(new Event("change", { bubbles: true }));
        return Number(option.value);
      }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return { error: "Independent battlefield formation selector missing.", tabs: [...document.querySelectorAll(".prep-workbench-tab")].map(node => node.textContent.trim()), slots: document.querySelectorAll(".roster-slot").length };
  })()`);
  if (typeof formationChoice !== "number") throw new Error("Formation workspace did not expose an alternate position: " + JSON.stringify(formationChoice));
  await evaluate(`(() => { const save = [...document.querySelectorAll(".formation-slot button")].find(node => node.textContent.trim() === "保存此角色的战场位置"); if (!save || save.disabled) throw new Error("Independent formation save control missing or disabled."); save.click(); return true; })()`);
  const formationSaved = await evaluate(`(async () => {
    const deadline = Date.now() + 15000;
    while (Date.now() < deadline) {
      const current = await (await fetch("/api/state")).json();
      const slot = current.preparation?.view?.draftSlots?.[0];
      if (slot?.cell === ${formationChoice}) return { cell: slot.cell, roleId: slot.roleId, currentWeaponId: slot.currentWeaponId };
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return null;
  })()`);
  if (!formationSaved || formationSaved.cell !== formationChoice || formationSaved.roleId !== saved.roleId || formationSaved.currentWeaponId !== saved.currentWeaponId)
    throw new Error("Independent formation update changed character identity/loadout or failed: " + JSON.stringify({ formationSaved, formationChoice, saved }));
  const lockAfterFormation = await evaluate(`(() => [...document.querySelectorAll("#prepRoot button")].find(node => node.textContent.includes("锁定玩家一阵容"))?.disabled ?? null)()`);
  if (lockAfterFormation !== false) throw new Error("Completing formation did not enable the seat lock control.");
  console.log("Preparation browser E2E passed: persistent character creation and selection, individual loadout, separate battlefield position assignment, formation-gated lock, skill inventory, resource workspace and order workspace.");
} finally { socket.close(); }
