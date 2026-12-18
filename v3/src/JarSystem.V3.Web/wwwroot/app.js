const $ = (selector) => document.querySelector(selector);
const defaultShapeCatalog = [
  { id: 1, name: "圆", symbol: "○", color: "#60a5fa" },
  { id: 2, name: "方", symbol: "□", color: "#a78bfa" },
  { id: 3, name: "长", symbol: "▱", color: "#34d399" },
  { id: 4, name: "三角", symbol: "△", color: "#fbbf24" }
];
// ===== 宿主限制与常量 =====
const HOST_LIMIT_DEFAULTS = { maxSimulationCycles: 1000, maxSchedulerTicks: 10000, maxRunUntilIdleTicks: 10000, maxPreviewBatchOrders: 100 };
const UNBOUNDED_CAPACITY = 2147483647;

// ===== 控制台状态与本地持久化 =====
function readStoredOrderInstances() {
  try {
    const parsed = JSON.parse(localStorage.getItem("v3-order-instances") || "[]");
    return Array.isArray(parsed) ? parsed : [];
  } catch { return []; }
}
const state = { world: null, worldReadSequence: 0, shapeCatalog: defaultShapeCatalog.map(x => ({...x})), shapeCatalogDirty: false, worldOptions: null, setupOptionsWorldId: null, hostLimits: { ...HOST_LIMIT_DEFAULTS }, orderInstances: readStoredOrderInstances(), planInitialized: false, supply: null, sourceLedger: [], preview: null, previewRequest: null, previewWorldVersion: null, previewSessionRevision: null, monitors: [], monitorBusy: false, monitorRefreshPending: false, monitorRefreshScheduled: false, runner: null, runnerCycles: null, runnerPollingBusy: false, lastEventRefreshCycle: null, meta: null, selectedView: "overview", jarReplayData: new Map(), jarReplayPositions: new Map(), executionReplayPositions: new Map(), jarReplayTimer: null };
function persistOrderInstances() {
  localStorage.setItem("v3-order-instances", JSON.stringify(state.orderInstances));
}
function reconcileOrderHandles(world) {
  const knownHandles = new Set((world?.executions || []).map(item => String(item.handle?.value || item.handle)));
  let changed = false;
  for (const item of state.orderInstances) {
    if (item.executionHandle && !knownHandles.has(String(item.executionHandle))) {
      item.executionHandle = null;
      changed = true;
    }
  }
  if (changed) persistOrderInstances();
  return changed;
}


// ===== 通用格式化与 API 封装 =====
const liquidLabel = (value) => ({ Empty: "空", Yin: "阴液", Yang: "阳液" }[value] || value || "—");
const liquidClass = (value) => value==="Yin"?"liquid-yin":value==="Yang"?"liquid-yang":"liquid-empty";
const liquidBadge = (value) => `<span class="liquid-badge ${liquidClass(value)}">${liquidLabel(value)}</span>`;
const zoneLabel = (value) => ({ Resource: "资源区", Main: "主工作台", Secondary: "从工作台", Order: "订单区" }[value] || value);
const shapeMeta = (name) => state.shapeCatalog.find(shape => shape.name === name) || { symbol: "◇", color: "#7dd3fc" };
const fmt = (value) => Number(value ?? 0).toLocaleString("zh-CN");
const capacityLabel = (value) => value == null ? "—" : Number(value) === UNBOUNDED_CAPACITY ? "无上限" : fmt(value);
const worldHealthLabel = (w) => w?.isFaulted ? "世界异常" : w?.isSealed ? "已启动 · 健康" : "开放装配";
const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (c) => ({ "&":"&amp;", "<":"&lt;", ">":"&gt;", '"':"&quot;", "'":"&#39;" }[c]));
async function api(path, options = {}) {
  const response = await fetch(path, { headers: { "Content-Type": "application/json" }, ...options });
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (!response.ok) {
    const detail = data?.result?.message || data?.result?.reason || data?.detail || data?.error || data?.message || data?.title;
    throw new Error(detail || (data?.result ? JSON.stringify(data.result) : response.statusText));
  }
  return data;
}
function toast(message, error = false) {
  const el = $("#toast"); el.textContent = message; el.className = "toast show" + (error ? " error" : "");
  window.clearTimeout(toast.timer); toast.timer = window.setTimeout(() => el.className = "toast", 2600);
}

// ===== 视图切换、元信息与诊断 =====
function showView(name) {
  state.selectedView = name;
  document.querySelectorAll(".nav").forEach(el => el.classList.toggle("active", el.dataset.view === name));
  document.querySelectorAll(".view").forEach(el => el.classList.toggle("active", el.id === "view-" + name));
  if (name === "supply") loadSupply();
  if (name === "commits") loadCommits();
  if (name === "executions") renderExecutions();
  if (name === "api") loadDiagnostics();
}
document.querySelectorAll(".nav").forEach(el => el.addEventListener("click", () => showView(el.dataset.view)));
document.querySelectorAll("[data-go]").forEach(el => el.addEventListener("click", () => showView(el.dataset.go)));
document.querySelectorAll("[data-scroll-order-warehouse]").forEach(el=>el.addEventListener("click",()=>{
  $("#orderWarehouseWorkspace")?.scrollIntoView({behavior:"smooth",block:"start"});
}));

async function loadMeta() {
  state.meta = await api("/api/meta");
  state.hostLimits = { ...HOST_LIMIT_DEFAULTS, ...(state.meta.hostLimits || {}) };
  $("#apiVersion").textContent = "API " + state.meta.apiVersion;
  $("#apiCapabilities").innerHTML = state.meta.capabilities.map(x => `<span class="tag">${esc(x)}</span>`).join("");
  $("#apiUnavailable").innerHTML = state.meta.unavailable.map(x => `<span class="tag">${esc(x)}</span>`).join("");
  syncLimitHints();
  await loadDiagnostics();
}
function syncLimitHints() {
  const limits = state.hostLimits;
  const setMax = (selector, value) => { const el = $(selector); if (el) el.max = value; };
  setMax("#simulationCycleCount", limits.maxSimulationCycles);
  setMax("#tickCount", limits.maxSchedulerTicks);
  setMax("#maxTicks", limits.maxRunUntilIdleTicks);
  const supplyHint = $("#supplyLimitHint");
  if (supplyHint) supplyHint.textContent = `单次批量上限：连续推进周期 1–${limits.maxSimulationCycles}；超出请分批执行（单次请求会独占会话线程）。`;
  const schedulerHint = $("#schedulerLimitHint");
  if (schedulerHint) schedulerHint.textContent = `单次批量上限：Ticks 1–${limits.maxSchedulerTicks}，最大 Tick 1–${limits.maxRunUntilIdleTicks}；超出请拆分请求。`;
  const monitorHint = $("#monitorLimitHint");
  if (monitorHint) monitorHint.textContent = `单次批量预览上限 ${limits.maxPreviewBatchOrders} 张订单；超出会自动分块请求。`;
}
async function loadDiagnostics() {
  try {
    const diagnostics = await api("/api/diagnostics");
    const errors = diagnostics.observerErrors || [];
    $("#diagnostics").innerHTML = [
      `<span class="tag">API ${esc(diagnostics.apiVersion)}</span>`,
      `<span class="tag">Last CommitId ${fmt(diagnostics.lastCommitId)}</span>`,
      `<span class="tag">${worldHealthLabel(diagnostics.snapshot)}</span>`,
      `<span class="tag">${errors.length} Observer Errors</span>`,
      ...errors.map(error => `<span class="tag danger-tag">${esc(error)}</span>`)
    ].join("");
  } catch (error) {
    $("#diagnostics").innerHTML = `<span class="tag danger-tag">${esc("诊断读取失败：" + error.message)}</span>`;
  }
}
function scheduleOrderMonitorRefresh() {
  if(!state.monitors.length)return;
  if(state.monitorBusy){state.monitorRefreshPending=true;return;}
  if(state.monitorRefreshScheduled)return;
  state.monitorRefreshScheduled=true;
  window.setTimeout(()=>{
    state.monitorRefreshScheduled=false;
    if(state.monitors.length)refreshOrderMonitors();
  },0);
}
function syncSetupFormFromOptions(options) {
  const setup = $("#worldSetupForm");
  if (!setup || !options) return;
  const setValue = (name, value) => { const el = setup.querySelector(`[name="${name}"]`); if (el) el.value = value; };
  setValue("resourceJarCapacity", options.resourceJarCapacity);
  setValue("resourceLiquidCapacity", options.resourceLiquidCapacity);
  setValue("initialResourceLiquidType", options.initialResourceLiquidType || "Empty");
  setValue("initialResourceLiquidCount", options.initialResourceLiquidCount ?? 0);
  setup.querySelectorAll('[name="resourceAcceptedLiquids"]').forEach(input => { input.checked = (options.resourceAcceptedLiquids || []).includes(input.value); });
}
function syncSetupStateFromWorld(world, options) {
  state.worldOptions = options || null;
  const worldId = String(world?.id?.value || world?.id || "");
  if (options && state.setupOptionsWorldId !== worldId) {
    state.setupOptionsWorldId = worldId;
    syncSetupFormFromOptions(options);
  }
}

// ===== 世界快照与总览渲染 =====
async function loadWorld(refreshMonitors=true) {
  const readSequence=++state.worldReadSequence;
  const current = await api("/api/state");
  if(readSequence!==state.worldReadSequence)return state.world;
  const previous=state.world;
  state.world = current.world;
  syncSetupStateFromWorld(state.world, current.worldOptions);
  const reconciledHandles = reconcileOrderHandles(state.world);
  state.supply = current.supply;
  state.sourceLedger = current.sourceLedger || [];
  if (state.world.shapeCatalog?.length && !state.shapeCatalogDirty) {
    const authoritativeCatalog = state.world.shapeCatalog.map(shape => ({...shape}));
    if (JSON.stringify(authoritativeCatalog) !== JSON.stringify(state.shapeCatalog)) {
      state.shapeCatalog = authoritativeCatalog;
      renderShapeCatalogEditor();
    }
  }
  renderWorld();
  renderSupply();
  if (reconciledHandles) renderOrderWarehouse();
  const changed=previous && (previous.version!==state.world.version || previous.sessionRevision!==state.world.sessionRevision);
  if(refreshMonitors && changed)scheduleOrderMonitorRefresh();
  return state.world;
}
function renderWorld() {
  const w = state.world; if (!w) return;
  if (state.preview && (w.version !== state.previewWorldVersion || w.sessionRevision !== state.previewSessionRevision))
    invalidateOrderPreview();
  $("#worldId").textContent = String(w.id?.value || w.id || "—").slice(0, 12);
  $("#worldVersion").textContent = fmt(w.version);
  $("#sessionRevision").textContent = fmt(w.sessionRevision);
  $("#schedulerTick").textContent = fmt(w.schedulerTick);
  $("#worldHealth").textContent = worldHealthLabel(w);
  $("#worldHealth").title = w.isFaulted ? "World 处于故障态，需要重建世界。" : w.isSealed ? "启动装配阶段已封存（Bootstrap 写入关闭）；世界仍可正常执行命令。" : "启动装配尚未封存，可继续写入启动配置。";
  $("#worldHealth").className = "status-pill " + (w.isFaulted ? "danger" : "success");
  const zones = w.zones || [];
  const totalJars = zones.reduce((n,z) => n + (z.jars?.length || 0), 0);
  const liquids = zones.reduce((n,z) => n + (z.liquidStocks || []).reduce((m,l) => m + l.count, 0), 0);
  $("#metrics").innerHTML = [
    ["World Version", w.version, "每次成功世界变化递增"],
    ["Session Revision", w.sessionRevision, "Runtime 会话变化版本"],
    ["Scheduler Tick", w.schedulerTick, "离散执行调度刻度"],
    ["当前 Jar", totalJars, "四区快照中的实例总数"],
    ["当前液体", liquids, "各区按液性分账的数量"],
    ["Execution", (w.executions || []).length, "包含已结束执行"]
  ].map(([label,value,hint]) => `<article class="metric"><small>${label}</small><strong>${fmt(value)}</strong><span>${hint}</span></article>`).join("");
  renderWorkbenches();
  renderWorldFlowBoard(w);
  renderExecutionActivity(w);
  const resourceZone = zones.find(zone => zone.zone === "Resource");
  if (resourceZone) {
    const acceptedLiquids = resourceZone.acceptedLiquids ?? state.worldOptions?.resourceAcceptedLiquids ?? [];
    const initialLiquidLabel = `${liquidLabel(state.worldOptions?.initialResourceLiquidType || "Empty")} ${fmt(state.worldOptions?.initialResourceLiquidCount || 0)}`;
    $("#resourceZoneConfig").innerHTML = `<div class="detail-row"><span>Jar Capacity</span><b>${capacityLabel(resourceZone.jarCapacity)}</b></div><div class="detail-row"><span>Liquid Capacity</span><b>${capacityLabel(resourceZone.liquidCapacity)}</b></div><div class="detail-row"><span>接受液性</span><b>${acceptedLiquids.length ? acceptedLiquids.map(liquidLabel).join(" / ") : "不接受液性"}</b></div><div class="detail-row"><span>初始散装液</span><b>${initialLiquidLabel}</b></div><div class="detail-row"><span>当前 Jar</span><b>${fmt(resourceZone.jars?.length || 0)}</b></div><div class="detail-row"><span>当前液体</span><b>${fmt(resourceZone.storedLiquidCount)}</b></div>`;
  }
  $("#rawSnapshot").textContent = JSON.stringify(w, null, 2);
  if(state.monitors?.length) { if(state.monitorBusy) state.monitorRefreshPending = true; else refreshOrderMonitors(); }
}
function renderWorldFlowBoard(world) {
  const order=["Resource","Main","Secondary","Order"];
  const zones=new Map((world.zones||[]).map(zone=>[zone.zone,zone]));
  $("#flowSnapshotVersion").textContent=`World Version ${world.version} · Session Revision ${world.sessionRevision}`;
  $("#worldFlowBoard").innerHTML=order.map((name,index)=>{
    const zone=zones.get(name);
    if(!zone)return "";
    const jars=zone.jars||[],liquids=zone.liquidStocks||[];
    const acceptedLiquids=(zone.acceptedLiquids||[]).map(liquidLabel).join(" / ")||"无";
    const workbench=(world.workbenches||[]).find(item=>String(item.id?.value||item.id)===String(zone.workbenchId?.value||zone.workbenchId));
    return `<section class="flow-zone flow-${name.toLowerCase()}">
      <div class="flow-zone-head"><div><span class="zone-kicker">ZONE ${index+1} / 4</span><h3>${zoneLabel(name)}</h3></div><span class="zone-count">${jars.length} JAR</span></div>
      <div class="flow-capacity">Zone Version ${zone.version} · Jar ${jars.length} / ${capacityLabel(zone.jarCapacity)} · Liquid ${liquids.reduce((n,x)=>n+x.count,0)} / ${capacityLabel(zone.liquidCapacity)}</div>
      <div class="flow-accepted">接受液性：${esc(acceptedLiquids)}</div>
      ${workbench?`<div class="flow-workbench"><span>已安装 Workbench</span><code title="${esc(workbench.id.value||workbench.id)}">${esc(String(workbench.id.value||workbench.id).slice(0,12))}</code><small>Main ${(workbench.mainShapes||[]).map(esc).join(" / ")||"—"} · Extra ${(workbench.extraShapes||[]).map(esc).join(" / ")||"—"} · Accept ${(workbench.acceptedLiquids||[]).map(liquidLabel).join(" / ")||"—"}</small></div>`:zone.workbenchId?`<div class="flow-workbench">Workbench ${esc(String(zone.workbenchId.value||zone.workbenchId))}</div>`:""}
      <div class="flow-resource-title">Jar 实例身份</div>
      <div class="flow-jars">${jars.length?jars.map(j=>{const meta=shapeMeta(j.type.shape);const id=String(j.id?.value||j.id);return `<div class="flow-jar ${liquidClass(j.type.liquid)} ${j.isLocked?"is-locked":""}" title="JarId: ${esc(id)}"><b style="color:${meta.color}">${esc(meta.symbol)} ${esc(j.type.shape)}</b>${liquidBadge(j.type.liquid)}<code>${esc(id.slice(0,12))}</code>${j.isLocked?'<em>LOCKED</em>':""}</div>`;}).join(""):'<div class="empty-inline">当前区域没有 Jar</div>'}</div>
      <div class="flow-resource-title">散装液库存</div>
      <div class="flow-liquids">${liquids.length?liquids.map(l=>`<div><span>${liquidLabel(l.type)}</span><b>${l.count}</b><small>可用 ${l.availableCount} · 预留 ${l.reservedCount}</small></div>`).join(""):'<div class="empty-inline">无散装液库存</div>'}</div>
    </section>`;
  }).join('<div class="flow-connector" aria-label="拓扑方向"><span>工序方向</span><b>→</b></div>');
}

function renderExecutionActivity(world) {
  const executions=world.executions||[];
  const active=executions.filter(e=>!["Delivered","Aborted","Failed"].includes(e.state));
  const locked=(world.zones||[]).flatMap(zone=>(zone.jars||[]).filter(j=>j.isLocked).map(j=>({zone:zone.zone,jar:j})));
  $("#executionActivity").innerHTML=active.length?active.map(e=>{
    const handle=String(e.handle?.value||e.handle);
    const owned=locked.filter(x=>String(x.jar.lockedBy?.value||x.jar.lockedBy||"")===handle);
    const pct=e.totalJars>0?Math.min(100,Math.round(e.deliveredJars/e.totalJars*100)):0;
    return `<article class="activity-card">
      <div class="card-top"><b>Execution · ${esc(handle.slice(0,12))}</b><span class="status-pill accent">${esc(e.state)}</span></div>
      <div class="activity-stage"><strong>${esc(e.stageName||"—")}</strong><span>Stage ${fmt(e.stageIndex)} · Step ${fmt(e.stepCount)} · Event ${fmt(e.eventCount)}</span></div>
      <div class="activity-progress"><div style="width:${pct}%"></div></div>
      <div class="activity-meta"><span>已交付 ${fmt(e.deliveredJars)} / ${fmt(e.totalJars)} Jar</span><span>实际代价 ${fmt(e.actualCost)}</span><span>当前锁定 Jar ${owned.length}</span></div>
      ${owned.length?`<div class="activity-identities">${owned.map(x=>{const id=String(x.jar.id?.value||x.jar.id);return `<code title="JarId ${esc(id)}">${esc(id.slice(0,10))} · ${esc(x.jar.type.shape)} / ${liquidLabel(x.jar.type.liquid)} · ${zoneLabel(x.zone)}</code>`;}).join("")}</div>`:""}
    </article>`;
  }).join(""):'<div class="empty-state">当前没有进行中的 Execution。启动订单后，这里会显示执行阶段、交付进度与快照中真实标记为 Locked 的 Jar。</div>';
  $("#executionActivityMeta").textContent=`World Version ${world.version} · Scheduler Tick ${world.schedulerTick} · 活动执行 ${active.length}`;
}

// ===== Workbench 与装配槽位 =====
function renderWorkbenches() {
  const list = state.world?.workbenches || [];
  $("#workbenchList").innerHTML = list.length ? list.map(w => `<article class="workbench-card"><div class="card-top"><b>Workbench</b><span class="status-pill ${w.installedAt ? "success" : ""}">${w.installedAt ? "已安装 · " + zoneLabel(w.installedAt) : "未安装"}</span></div><code>${esc(w.id.value || w.id)}</code><div class="workbench-spec"><span>Jar ${w.jarCapacity}</span><span>Liquid ${w.liquidCapacity}</span><span>Main ${(w.mainShapes || []).join(" / ") || "—"}</span><span>Extra ${(w.extraShapes || []).join(" / ") || "—"}</span><span>Accept ${(w.acceptedLiquids || []).map(liquidLabel).join(" / ") || "—"}</span></div><small>液体库存：${liquidLabel(w.storedLiquidType)} ${w.storedLiquidCount} · 预留 ${w.reservedLiquidCount}</small>${w.installedAt ? `<button class="button subtle" data-detach-slot="${w.installedAt}">从 ${zoneLabel(w.installedAt)} 卸载</button>` : ""}</article>`).join("") : '<div class="empty-state">当前没有 Workbench 实例。</div>';
  const uninstalled = list.filter(w => !w.installedAt);
  const installedSlots = new Map(list.filter(w => w.installedAt).map(w => [w.installedAt, w]));
  const freeSlots = ["Main", "Secondary"].filter(slot => !installedSlots.has(slot));
  const slotSelect = $("#attachSlot");
  if (slotSelect) {
    const previous = slotSelect.value;
    slotSelect.innerHTML = ["Main", "Secondary"].map(slot => {
      const occupied = installedSlots.get(slot);
      const label = occupied ? `已占用（${esc(String(occupied.id?.value || occupied.id).slice(0, 8))}）` : "空槽";
      return `<option value="${slot}" ${occupied ? "disabled" : ""}>${slot} · ${label}</option>`;
    }).join("");
    slotSelect.value = freeSlots.includes(previous) ? previous : (freeSlots[0] || "");
  }
  const workbenchSelect = $("#workbenchSelect");
  if (workbenchSelect) {
    const previous = workbenchSelect.value;
    workbenchSelect.innerHTML = uninstalled.length
      ? uninstalled.map(w => `<option value="${esc(w.id.value || w.id)}">${esc(String(w.id.value || w.id))}</option>`).join("")
      : '<option value="">没有可安装实例</option>';
    if (uninstalled.some(w => String(w.id.value || w.id) === previous)) workbenchSelect.value = previous;
  }
  $("#attachSubmitBtn").disabled = !freeSlots.length || !uninstalled.length;
  const attachHint = $("#attachHint");
  if (attachHint) attachHint.textContent = !freeSlots.length
    ? "Main / Secondary 均已占用；请先从槽位卸载一个 Workbench。"
    : !uninstalled.length
      ? "没有未安装的 Workbench 实例；请先创建实例。"
      : `可选空槽：${freeSlots.join(" / ")}；只列出尚未安装的 Workbench 实例。`;
  $("#workbenchDetails").innerHTML = list.map(w => `<div class="detail-row"><code>${esc(w.id.value || w.id)}</code><span>${w.installedAt ? zoneLabel(w.installedAt) : "未安装"}</span></div>`).join("");
}

$("#workbenchList").addEventListener("click", async (event) => {
  const button = event.target.closest("[data-detach-slot]");
  if (!button) return;
  try {
    const slot = button.dataset.detachSlot;
    await api("/api/workbenches/" + encodeURIComponent(slot) + "/detach", {method:"POST"});
    await loadWorld();
    toast("Workbench 已从槽位卸载；实例仍保留");
  } catch(e) { toast(e.message,true); }
});

// ===== 形状目录编辑 =====
function renderShapeCatalogEditor() {
  const names = state.shapeCatalog.map(shape => shape.name);
  $("#shapeCatalogNames").innerHTML = state.shapeCatalog.map(shape => `<option value="${esc(shape.name)}">${esc(shape.symbol)}</option>`).join("");
  document.querySelectorAll("[data-shape-input]").forEach(input => {
    input.setAttribute("list", "shapeCatalogNames");
    if ((input.matches("[data-order-shape], input[name='shape']")) && !names.includes(input.value))
      input.value = names[0] || "";
  });
  const mainInput = document.querySelector('input[name="mainShapes"]');
  const extraInput = document.querySelector('input[name="extraShapes"]');
  const retainedMain = (mainInput?.value || "").split(",").map(x => x.trim()).filter(x => names.includes(x));
  const main = retainedMain.length ? [...new Set(retainedMain)] : names.slice(0, Math.min(2, names.length));
  if (mainInput) mainInput.value = main.join(",");
  const retainedExtra = (extraInput?.value || "").split(",").map(x => x.trim()).filter(x => names.includes(x) && !main.includes(x));
  const extra = retainedExtra.length ? [...new Set(retainedExtra)] : names.filter(x => !main.includes(x)).slice(0, 1);
  if (extraInput) extraInput.value = extra.join(",");
  $("#shapeCatalogEditor").innerHTML = state.shapeCatalog.map((shape, index) => `
    <div class="shape-definition-row" data-shape-row>
      <label>ID <input type="number" min="1" step="1" data-shape-id value="${shape.id}" required></label>
      <label>名称 <input type="text" data-shape-name value="${esc(shape.name)}" required></label>
      <label>符号 <input type="text" data-shape-symbol value="${esc(shape.symbol)}" required></label>
      <label>颜色 <input type="color" data-shape-color value="${/^#[0-9a-fA-F]{6}$/.test(shape.color) ? shape.color : "#7dd3fc"}"></label>
      <button class="button tiny danger" type="button" data-remove-shape="${index}">移除</button>
    </div>`).join("");
}
$("#addShapeDefinitionBtn").addEventListener("click", () => {
  state.shapeCatalog = readShapeCatalogEditor();
  const nextId = Math.max(0, ...state.shapeCatalog.map(shape => Number(shape.id) || 0)) + 1;
  state.shapeCatalog.push({ id: nextId, name: "新形状" + nextId, symbol: "◇", color: "#7dd3fc" });
  state.shapeCatalogDirty = true;
  renderShapeCatalogEditor();
});
$("#shapeCatalogEditor").addEventListener("click", event => {
  const button = event.target.closest("[data-remove-shape]");
  if (!button) return;
  state.shapeCatalog = readShapeCatalogEditor();
  if (state.shapeCatalog.length <= 1) { toast("至少保留一种形状", true); return; }
  state.shapeCatalog.splice(Number(button.dataset.removeShape), 1);
  state.shapeCatalogDirty = true;
  renderShapeCatalogEditor();
});
$("#shapeCatalogEditor").addEventListener("input", () => {
  state.shapeCatalogDirty = true;
  const rows = [...$("#shapeCatalogEditor").querySelectorAll("[data-shape-row]")];
  $("#shapeCatalogNames").innerHTML = rows.map(row => {
    const name = row.querySelector("[data-shape-name]").value.trim();
    const symbol = row.querySelector("[data-shape-symbol]").value.trim();
    return name ? `<option value="${esc(name)}">${esc(symbol)}</option>` : "";
  }).join("");
});
function readShapeCatalogEditor() {
  return [...$("#shapeCatalogEditor").querySelectorAll("[data-shape-row]")].map(row => ({
    id: Number(row.querySelector("[data-shape-id]").value),
    name: row.querySelector("[data-shape-name]").value.trim(),
    symbol: row.querySelector("[data-shape-symbol]").value.trim(),
    color: row.querySelector("[data-shape-color]").value
  }));
}
renderShapeCatalogEditor();


// ===== 世界启动配置表单 =====
$("#worldSetupForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  const accepted = form.getAll("resourceAcceptedLiquids");
  const resourceJarCapacity=Number(form.get("resourceJarCapacity"));
  const resourceLiquidCapacity=Number(form.get("resourceLiquidCapacity"));
  const initialResourceLiquidType = form.get("initialResourceLiquidType") || "Empty";
  const initialResourceLiquidCount = Number(form.get("initialResourceLiquidCount"));
  if(!Number.isInteger(resourceJarCapacity)||resourceJarCapacity<1||!Number.isInteger(resourceLiquidCapacity)||resourceLiquidCapacity<1||accepted.length===0) {
    toast("资源区 Jar/液体容量必须为正整数，且至少接受一种液性。",true);return;
  }
  if(!["Empty","Yin","Yang"].includes(initialResourceLiquidType)||!Number.isInteger(initialResourceLiquidCount)||initialResourceLiquidCount<0||initialResourceLiquidCount>resourceLiquidCapacity||(initialResourceLiquidCount>0&&(initialResourceLiquidType==="Empty"||!accepted.includes(initialResourceLiquidType)))) {
    toast("初始散装液配置无效：数量须为 0 到资源区液体容量之间；数量大于 0 时必须选择资源区接受的阴液或阳液。",true);return;
  }
  const shapeCatalog = readShapeCatalogEditor();
  const names = shapeCatalog.map(shape => shape.name);
  if (!shapeCatalog.length || shapeCatalog.some(shape => !Number.isInteger(shape.id) || shape.id <= 0 || !shape.name || !shape.symbol) ||
      new Set(shapeCatalog.map(shape => shape.id)).size !== shapeCatalog.length ||
      new Set(names).size !== names.length) {
    toast("形状目录无效：ID / 名称必须唯一，且名称和符号不能为空", true); return;
  }
  if (!window.confirm("这会销毁当前 Session 并创建一个新 World。确定继续吗？")) return;
  const options = {
    shapeCatalog,
    mainWorkbench: null,
    secondaryWorkbench: null,
    initialResourceLiquidType: form.get("initialResourceLiquidType"),
    initialResourceLiquidCount: initialResourceLiquidCount,
    resourceJarCapacity,
    resourceLiquidCapacity,
    resourceAcceptedLiquids: accepted
  };
  try {
    if(state.runner?.running) { state.runner=await api("/api/simulation/runner/stop",{method:"POST"}); renderWorldRunner(); }
    const result = await api("/api/world/recreate", { method:"POST", body:JSON.stringify(options) });
    state.planInitialized = false;
    state.monitors = [];
    state.orderInstances.forEach(item=>item.executionHandle=null);
    persistOrderInstances();
    state.preview = null; state.previewRequest = null;
    $("#startOrderBtn").disabled = true;
    state.world = result.snapshot;
    await loadWorld();
    state.shapeCatalog = shapeCatalog;
    state.shapeCatalogDirty = false;
    renderShapeCatalogEditor();
    $("#worldSetupResult").textContent = "新 World 已创建：" + String(state.world.id?.value || state.world.id);
    renderOrderWarehouse();
    toast("空 World 已按基础配置重建；请创建并装配 Workbench、生产器和订单");
    showView("overview");
  } catch (error) { toast(error.message, true); }
});


// ===== 资源生产、供给与人工注入 =====
async function loadSupply() {
  // Supply and its source ledger are part of the same authoritative read as World.
  return loadWorld();
}
function renderSupply() {
  const s = state.supply; if (!s) return;
  $("#supplyCycle").textContent = "Simulation Cycle " + s.simulationCycle;
  $("#producerGrid").innerHTML = s.producers.map(p => `<article class="producer-card">
    <div class="card-top"><div><span class="zone-kicker">${p.kind} PRODUCER</span><h3>${esc(p.resourceType)}</h3></div><span class="status-pill ${p.status === "Faulted" ? "danger" : p.status === "Paused" ? "" : "success"}">${p.status}</span></div>
    <code>${esc(p.producerId)}</code>
    <div class="rate-display"><strong>${p.unitsPerInterval}</strong><span>units / ${p.intervalCycles} cycles</span><small>精确整数累加器 · 当前 ${p.accumulator}</small></div>
    <div class="producer-stats"><span>累计产出 <b>${fmt(p.producedTotal)}</b></span><span>累计交付 <b>${fmt(p.deliveredTotal)}</b></span><span>缓冲 <b>${p.buffered} / ${p.bufferCapacity}</b></span><span>阻塞 <b>${fmt(p.blockedTotal)}</b></span><span>交付速率 <b>${p.deliveryRate} / cycle</b></span><span>Last Commit <b>${p.lastCommitId}</b></span></div>
    <div class="producer-controls"><button class="button subtle" data-pause="${esc(p.producerId)}" data-paused="${!p.paused}">${p.paused ? "恢复生产" : "暂停生产"}</button><button class="button danger" data-delete-producer="${esc(p.producerId)}">删除生产器</button></div>
    <div class="producer-config" data-producer-config="${esc(p.producerId)}">
      ${p.kind === "Jar" ? `<label>形状 <input data-config-shape list="shapeCatalogNames" value="${esc(p.shape ?? "")}"></label>` : ""}
      <label>液性 <select data-config-liquid>${(p.kind === "Jar" ? [["Empty","空"],["Yin","阴液"],["Yang","阳液"]] : [["Yin","阴液"],["Yang","阳液"]]).map(([value,label]) => `<option value="${value}" ${p.liquid === value ? "selected" : ""}>${label}</option>`).join("")}</select></label>
      <label>产量 <input type="number" min="1" data-config-units value="${p.unitsPerInterval}"></label>
      <label>周期 <input type="number" min="1" data-config-cycles value="${p.intervalCycles}"></label>
      <label>缓冲容量 <input type="number" min="1" data-config-capacity value="${p.bufferCapacity}"></label>
      <label>交付速率 <input type="number" min="1" data-config-delivery value="${p.deliveryRate}"></label>
      <button class="button tiny" data-save-producer="${esc(p.producerId)}">保存配置</button>
    </div>
    ${p.lastError ? `<p class="error-text">${esc(p.lastError)}</p>` : ""}
  </article>`).join("");
  $("#sourceLedger").innerHTML = state.sourceLedger.length ? `<table><thead><tr><th>资源类型</th><th>初始库存</th><th>生产交付</th><th>人工注入</th><th>当前库存</th></tr></thead><tbody>${state.sourceLedger.map(x => `<tr><td>${esc(x.resourceType)}</td><td>${fmt(x.initialStock)}</td><td>${fmt(x.producerDelivered)}</td><td>${fmt(x.manualInjected)}</td><td><b>${fmt(x.currentStock)}</b></td></tr>`).join("")}</tbody></table>` : '<div class="empty-state">尚无资源来源记录。</div>';
  $("#deliveryLedger").innerHTML = s.recentDeliveries.length ? `<table><thead><tr><th>Cycle</th><th>Producer</th><th>Resource</th><th>Count</th><th>CommitId</th><th>Identity / Batch</th></tr></thead><tbody>${s.recentDeliveries.slice().reverse().map(d => `<tr><td>${d.simulationCycle}</td><td>${esc(d.producerId)}</td><td>${esc(d.resourceType)}</td><td>${d.count}</td><td>${d.commitId}</td><td><code>${esc(d.identityRange)}</code></td></tr>`).join("")}</tbody></table>` : '<div class="empty-state">尚无成功交付记录。推进供给周期开始生产。</div>';
}
$("#producerGrid").addEventListener("click", async (event) => {
  const pause = event.target.closest("[data-pause]");
  const save = event.target.closest("[data-save-producer]");
  const remove = event.target.closest("[data-delete-producer]");
  try {
    if (pause) await api(`/api/supply/producers/${encodeURIComponent(pause.dataset.pause)}/pause`, { method:"POST", body:JSON.stringify({paused:pause.dataset.paused === "true"}) });
    if (save) {
      const id = save.dataset.saveProducer;
      const card = save.closest(".producer-card");
      const value = selector => card.querySelector(selector)?.value;
      await api(`/api/supply/producers/${encodeURIComponent(id)}`, {method:"PUT",body:JSON.stringify({
        shape:value("[data-config-shape]") || null, liquid:value("[data-config-liquid]"),
        unitsPerInterval:Number(value("[data-config-units]")), intervalCycles:Number(value("[data-config-cycles]")),
        bufferCapacity:Number(value("[data-config-capacity]")), deliveryRate:Number(value("[data-config-delivery]"))
      })});
    }
    if (remove) {
      if (!confirm("删除该生产器？只有缓冲区为空时才能删除。")) return;
      await api(`/api/supply/producers/${encodeURIComponent(remove.dataset.deleteProducer)}`, {method:"DELETE"});
    }
    await loadSupply(); toast("生产器配置已更新");
  } catch (e) { toast(e.message, true); }
});

async function refreshAfterResourceCommand(message) {
  await loadWorld();
  toast(message);
}
async function refreshAfterRegisteredTransfer(response, message) {
  const registration = response?.result ?? {};
  const detail = registration.movementRegistrationId == null
    ? ""
    : "（登记号 " + registration.movementRegistrationId + " · 位次 " + registration.movementChannelPosition + "）";
  // 跨区命令只登记，移动发生在后续 tick；这里立即推进一拍，让 UI 从快照读到物理结果。
  await api("/api/scheduler/tick", { method: "POST" });
  await loadWorld();
  await loadWorldFlowEvents();
  toast(message + detail + "；已推进一个 tick 处理通道");
}
$("#manualJarForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f = new FormData(event.currentTarget);
  try {
    await api("/api/resources/jars", { method:"POST", body:JSON.stringify({
      zone:"Resource", type:{shape:String(f.get("shape")).trim(), liquid:f.get("liquid")}
    })});
    await refreshAfterResourceCommand("人工 Jar 注入成功");
  } catch(e) { toast(e.message,true); }
});
$("#manualLiquidForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f = new FormData(event.currentTarget);
  try {
    await api("/api/resources/liquids", { method:"POST", body:JSON.stringify({
      zone:"Resource", type:f.get("type"), count:Number(f.get("count"))
    })});
    await refreshAfterResourceCommand("人工液体注入成功");
  } catch(e) { toast(e.message,true); }
});
$("#removeJarForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f = new FormData(event.currentTarget);
  try {
    await api("/api/resources/jars", { method:"DELETE", body:JSON.stringify({
      zone:f.get("zone"), jarId:{value:f.get("jarId").trim()}
    })});
    await refreshAfterResourceCommand("Jar 已移除");
  } catch(e) { toast(e.message,true); }
});
$("#transferJarForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f = new FormData(event.currentTarget);
  try {
    const response = await api("/api/resources/jars/transfer", { method:"POST", body:JSON.stringify({
      source:{zone:f.get("source"),workbench:null},
      target:{zone:f.get("target"),workbench:null},
      jarId:{value:f.get("jarId").trim()}
    })});
    await refreshAfterRegisteredTransfer(response, "Jar 转移已登记");
  } catch(e) { toast(e.message,true); }
});
$("#removeLiquidForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f = new FormData(event.currentTarget);
  try {
    await api("/api/resources/liquids", { method:"DELETE", body:JSON.stringify({
      zone:f.get("zone"), count:Number(f.get("count")), type:f.get("type") || null
    })});
    await refreshAfterResourceCommand("液体已移除");
  } catch(e) { toast(e.message,true); }
});
$("#transferLiquidForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f = new FormData(event.currentTarget);
  try {
    const response = await api("/api/resources/liquids/transfer", { method:"POST", body:JSON.stringify({
      source:{zone:f.get("source"),workbench:null},
      target:{zone:f.get("target"),workbench:null},
      type:f.get("type")
    })});
    await refreshAfterRegisteredTransfer(response, "液体转移已登记");
  } catch(e) { toast(e.message,true); }
});
function producerFormPayload(form) {
  const f = new FormData(form);
  return {
    shape: f.get("shape") || undefined, liquid: f.get("liquid"),
    unitsPerInterval: Number(f.get("unitsPerInterval")), intervalCycles: Number(f.get("intervalCycles")),
    bufferCapacity: Number(f.get("bufferCapacity")), deliveryRate: Number(f.get("deliveryRate"))
  };
}
$("#createJarProducerForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = event.currentTarget;
  const submit = event.submitter;
  if (submit) submit.disabled = true;
  try {
    const payload = producerFormPayload(form);
    await api("/api/supply/producers/jar", {method:"POST",body:JSON.stringify(payload)});
    form.reset();
    await loadWorld();
    toast("Jar 生产器已创建，生产器列表与资源总览已同步");
  } catch (error) { toast(error.message, true); }
  finally { if (submit) submit.disabled = false; }
});
$("#createLiquidProducerForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = event.currentTarget;
  const submit = event.submitter;
  if (submit) submit.disabled = true;
  try {
    const payload = producerFormPayload(form);
    await api("/api/supply/producers/liquid", {method:"POST",body:JSON.stringify(payload)});
    form.reset();
    await loadWorld();
    toast("散装液生产器已创建，生产器列表与资源总览已同步");
  } catch (error) { toast(error.message, true); }
  finally { if (submit) submit.disabled = false; }
});


// ===== 自动运行器控制 =====
function renderWorldRunner() {
  const runner=state.runner;
  if(!runner)return;
  const status=$("#worldRunStatus"),button=$("#worldRunToggleBtn"),hint=$("#runnerSidebarHint");
  status.textContent=runner.running?"世界运行中":"自动运行已暂停";
  status.className="status-pill "+(runner.running?"success":"");
  button.textContent=runner.running?"暂停世界":"初始化并启动";
  button.className="button "+(runner.running?"subtle":"primary");
  hint.textContent=runner.running?`自动运行 · 每 ${runner.intervalMilliseconds} ms · ${fmt(runner.completedCycles)} 周期`:"手动推进 · 自动运行已暂停";
  status.title=runner.lastError?"自动运行停止："+runner.lastError:runner.lastCycleAt?("最近周期："+runner.lastCycleAt):"";
}
async function pollWorldRunner(forceRefresh=false) {
  if(state.runnerPollingBusy)return;
  state.runnerPollingBusy=true;
  try {
    const runner=await api("/api/simulation/runner");
    const advanced=state.runnerCycles===null||runner.completedCycles!==state.runnerCycles;
    const faultStopped=state.runner?.running===true&&!runner.running&&!!runner.lastError;
    state.runner=runner;
    state.runnerCycles=runner.completedCycles;
    renderWorldRunner();
    if(forceRefresh||advanced||faultStopped) {
      await loadWorld();
      if (advanced || faultStopped) await loadDiagnostics();
      if(runner.completedCycles>0 && runner.completedCycles%4===0 && state.lastEventRefreshCycle!==runner.completedCycles) {
        state.lastEventRefreshCycle=runner.completedCycles;
        await loadWorldFlowEvents();
      }
    }
  } catch(error) {
    $("#worldRunStatus").textContent="运行状态读取失败";
    $("#worldRunStatus").title=error.message;
  } finally { state.runnerPollingBusy=false; }
}
$("#worldRunToggleBtn").addEventListener("click",async()=>{
  const button=$("#worldRunToggleBtn");
  button.disabled=true;
  try {
    if(state.runner?.running) {
      state.runner=await api("/api/simulation/runner/stop",{method:"POST"});
      toast("世界自动运行已暂停");
    } else {
      await loadWorld();
      await initializeOrderPlan();
      state.runner=await api("/api/simulation/runner/start",{method:"POST",body:JSON.stringify({intervalMilliseconds:Number($("#worldRunInterval").value)})});
      const assigned=state.orderInstances.filter(item=>item.assignment==="A"||item.assignment==="B").length;
      toast(`世界初始化完成：已求解 ${assigned} 张已装配订单，开始持续生产与调度`);
    }
    renderWorldRunner();
  } catch(error) { toast(error.message,true); }
  finally { button.disabled=false; }
});

$("#supplyCycleBtn").addEventListener("click", async () => { try { state.supply = await api("/api/supply/cycle",{method:"POST"}); await loadWorld(); renderSupply(); toast("供给周期已推进；未推进 Scheduler"); } catch(e){toast(e.message,true);} });
$("#simulationCyclesBtn").addEventListener("click", async () => {
  const count = Number($("#simulationCycleCount").value);
  const maxCycles = state.hostLimits.maxSimulationCycles;
  if (!Number.isInteger(count) || count < 1 || count > maxCycles) {
    toast(`周期数必须是 1 到 ${maxCycles} 的整数`, true);
    return;
  }
  const button = $("#simulationCyclesBtn");
  button.disabled = true;
  const original = button.textContent;
  button.textContent = "世界推进中…";
  try {
    const result = await api(`/api/simulation/cycles/${count}`, {method:"POST"});
    state.world = result.world;
    state.supply = result.supply;
    renderWorld();
    renderSupply();
    await loadWorld();
    await loadWorldFlowEvents();
    await refreshOrderMonitors();
    toast(`已完成 ${result.completedCycles} 个模拟周期`);
  } catch (error) {
    toast(error.message, true);
    await loadWorld();
    await loadSupply();
  } finally {
    button.disabled = false;
    button.textContent = original;
  }
});
$("#simulationCycleBtn").addEventListener("click", async () => {
  try {
    await api("/api/simulation/cycle",{method:"POST"});
    await loadWorld();
    await loadWorldFlowEvents();
    toast("供给已先执行，随后推进一个 Scheduler Tick");
  } catch(e){toast(e.message,true);}
});

$("#workbenchForm").addEventListener("submit", async (event) => {
  event.preventDefault(); const f = new FormData(event.currentTarget);
  const body = {jarCapacity:Number(f.get("jarCapacity")),liquidCapacity:Number(f.get("liquidCapacity")),mainShapes:String(f.get("mainShapes")).split(",").map(x=>x.trim()).filter(Boolean),extraShapes:String(f.get("extraShapes")).split(",").map(x=>x.trim()).filter(Boolean),acceptedLiquids:f.getAll("acceptedLiquids"),storedLiquidType:f.get("storedLiquidType"),storedLiquidCount:Number(f.get("storedLiquidCount"))};
  const mainSet = new Set(body.mainShapes), extraSet = new Set(body.extraShapes);
  const catalogNames = new Set(state.shapeCatalog.map(shape=>shape.name));
  const valid =
    Number.isInteger(body.jarCapacity) && body.jarCapacity > 0 &&
    Number.isInteger(body.liquidCapacity) && body.liquidCapacity > 0 &&
    body.mainShapes.length >= 1 && body.mainShapes.length <= 2 &&
    mainSet.size === body.mainShapes.length && extraSet.size === body.extraShapes.length &&
    body.mainShapes.every(shape=>catalogNames.has(shape)) &&
    body.extraShapes.every(shape => !mainSet.has(shape) && catalogNames.has(shape)) &&
    body.acceptedLiquids.length > 0 &&
    body.acceptedLiquids.every(liquid=>liquid==="Yin"||liquid==="Yang") &&
    body.acceptedLiquids.includes(body.storedLiquidType) &&
    Number.isInteger(body.storedLiquidCount) && body.storedLiquidCount >= 0 &&
    body.storedLiquidCount <= body.liquidCapacity;
  if (!valid) {
    $("#createdWorkbench").textContent = "请检查配置：主形状 1–2 种且均在目录内；附加形状必须在目录内且不重复；容量为正数；接受液性只能是阴/阳，且必须包含存量液性。";
    toast("Workbench 配置不合法，请检查表单提示", true);
    return;
  }
  const button = event.submitter;
  if (button) button.disabled = true;
  try {
    const r=await api("/api/workbenches",{method:"POST",body:JSON.stringify(body)});
    $("#createdWorkbench").textContent="已创建："+(r.workbenchId.value||r.workbenchId);
    await loadWorld();
    toast("Workbench 实例已创建，尚未安装");
  } catch(e) {
    $("#createdWorkbench").textContent="创建失败："+e.message;
    toast("Workbench 创建失败："+e.message,true);
  } finally { if (button) button.disabled = false; }
});
$("#attachForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const f=new FormData(event.currentTarget), button=event.submitter;
  const slot=f.get("slot"), workbenchId=f.get("workbenchId");
  if(!slot||!workbenchId){toast("请选择空槽与未安装的 Workbench 实例",true);return;}
  if(button)button.disabled=true;
  try {
    await api("/api/workbenches/attach",{method:"POST",body:JSON.stringify({slot,workbenchId:{value:workbenchId}})});
    await loadWorld();
    toast("Workbench 已安装");
  } catch(e) { toast("Workbench 安装失败："+e.message,true); }
  finally { if(button)button.disabled=false; }
});


// ===== 订单需求、预览与订单仓库 =====
function addOrderLine(shape = "", liquid = "Empty", count = 1) {
  const row = document.createElement("div");
  row.className = "order-line";
  row.innerHTML = `<label>形状 <input data-order-shape data-shape-input list="shapeCatalogNames" value="${esc(shape)}" placeholder="从本世界目录选择" required></label>
    <label>液性 <select data-order-liquid><option value="Empty" ${liquid==="Empty"?"selected":""}>空</option><option value="Yin" ${liquid==="Yin"?"selected":""}>阴</option><option value="Yang" ${liquid==="Yang"?"selected":""}>阳</option></select></label>
    <label>数量 <input data-order-count type="number" min="1" step="1" value="${count}" required></label>
    <button class="button danger subtle" data-remove-order-line type="button" aria-label="移除此需求">移除</button>`;
  $("#orderLines").append(row);
  updateOrderSummary();
}
function readOrderLines() {
  return [...document.querySelectorAll(".order-line")].map(row => ({
    type: { shape: row.querySelector("[data-order-shape]").value.trim(), liquid: row.querySelector("[data-order-liquid]").value },
    count: Number(row.querySelector("[data-order-count]").value)
  }));
}
function currentOrderRequest(type = "A") {
  const lines = readOrderLines();
  if (!lines.length) throw new Error("订单至少需要一条 JarType 需求。");
  if (lines.some(line => !line.type.shape || !Number.isInteger(line.count) || line.count <= 0))
    throw new Error("每条需求都必须填写形状，数量必须是正整数。");
  const unique = new Set(lines.map(line => JSON.stringify([line.type.shape, line.type.liquid])));
  if (unique.size > 9) throw new Error("单个订单最多包含 9 种不同 JarType 需求。");
  const total=lines.reduce((sum,line)=>sum+line.count,0);
  if(total>9)throw new Error("单个订单的 Jar 总数量不能超过 9。");
  const liquids=new Set(lines.map(line=>line.type.liquid).filter(value=>value==="Yin"||value==="Yang"));
  if(liquids.size>1)throw new Error("同一张订单不能混合阴液和阳液需求，请拆成两张订单。");
  const names=new Set(state.shapeCatalog.map(shape=>shape.name));
  if(lines.some(line=>!names.has(line.type.shape)))throw new Error("订单包含当前形状目录中不存在的形状。");
  return { type, lines };
}
function updateOrderSummary() {
  const rows = readOrderLines();
  const valid = rows.filter(line => line.type.shape && Number.isInteger(line.count) && line.count > 0);
  const unique = new Set(valid.map(line => JSON.stringify([line.type.shape, line.type.liquid])));
  const total = valid.reduce((sum, line) => sum + line.count, 0);
  $("#orderSummary").textContent = `${unique.size} 种不同 JarType · ${rows.length} 条需求行 · 合计 ${fmt(total)} 只 Jar`;
  $("#addOrderLineBtn").disabled = rows.length >= 9;
}
function invalidateOrderPreview() {
  state.preview = null;
  state.previewRequest = null;
  $("#startOrderBtn").disabled = true;
  $("#previewResult").className = "empty-state";
  $("#previewResult").textContent = "需求或 World 状态已变化。请重新 Preview 后再启动。";
}
$("#orderLines").addEventListener("input", () => { updateOrderSummary(); invalidateOrderPreview(); });
$("#orderLines").addEventListener("change", () => { updateOrderSummary(); invalidateOrderPreview(); });
$("#orderLines").addEventListener("click", event => {
  const remove = event.target.closest("[data-remove-order-line]");
  if (!remove) return;
  if (document.querySelectorAll(".order-line").length <= 1) { toast("订单至少保留一条需求行", true); return; }
  remove.closest(".order-line").remove();
  updateOrderSummary();
  invalidateOrderPreview();
});
$("#addOrderLineBtn").addEventListener("click", () => {
  if (document.querySelectorAll(".order-line").length >= 9) return;
  addOrderLine();
  invalidateOrderPreview();
});
// Order instances are drafts until assigned to A or B; no per-form Preview/Start action.
$("#orderForm").addEventListener("submit", event => {
  event.preventDefault();
  const form=event.currentTarget;
  try {
    const request=currentOrderRequest("A");
    const name=String(new FormData(form).get("orderName")||"").trim();
    if(!name)throw new Error("请为订单实例填写名称。");
    const instance={id:crypto.randomUUID(),name,assignment:null,lines:request.lines.map(line=>({type:{...line.type},count:line.count})),createdAt:new Date().toISOString(),executionHandle:null};
    state.orderInstances.push(instance);
    persistOrderInstances();
    renderOrderWarehouse();
    form.querySelector('[name="orderName"]').value="";
    toast("订单实例已创建并放入未分配仓库；尚未求解或占用资源");
  } catch(error) { toast(error.message,true); }
});
function orderRequestFor(instance) {
  if(!instance || !["A","B"].includes(instance.assignment))throw new Error("订单尚未装配到 A 或 B 区域。");
  return {type:instance.assignment,lines:instance.lines.map(line=>({type:{...line.type},count:line.count}))};
}
function renderOrderWarehouse() {
  const groups={unassigned:[],A:[],B:[]};
  for(const item of state.orderInstances)groups[item.assignment==="A"?"A":item.assignment==="B"?"B":"unassigned"].push(item);
  const render=(items)=>items.length?items.map(item=>{
    const assignment=item.assignment||"";
    return `<article class="warehouse-order-card">
      <div class="card-top"><b>${esc(item.name)}</b><button class="button tiny danger subtle" data-delete-order="${item.id}">删除</button></div>
      <code>${esc(item.id.slice(0,12))}</code>
      <div class="requirement-list">${item.lines.map(line=>`<span>${esc(line.type.shape)} · ${liquidBadge(line.type.liquid)} × ${line.count}</span>`).join("")}</div>
      <label>装配区域 <select data-order-assignment="${item.id}"><option value="" ${!assignment?"selected":""}>未分配（留在仓库）</option><option value="A" ${assignment==="A"?"selected":""}>A · 主工作台路线</option><option value="B" ${assignment==="B"?"selected":""}>B · 主 + 从工作台路线</option></select></label>
      <small>${item.executionHandle?"Execution："+esc(String(item.executionHandle).slice(0,12)):assignment?"已装配，等待世界初始化":"尚未装配"}</small>
    </article>`;
  }).join(""):'<div class="empty-state">暂无订单实例。</div>';
  $("#orderWarehouseUnassigned").innerHTML=render(groups.unassigned);
  $("#orderWarehouseA").innerHTML=render(groups.A);
  $("#orderWarehouseB").innerHTML=render(groups.B);
  $("#orderWarehouseCount").textContent=`${state.orderInstances.length} 个订单 · A区 ${groups.A.length} · B区 ${groups.B.length} · 未分配 ${groups.unassigned.length}`;
}
document.querySelector(".order-warehouse-grid").addEventListener("change",event=>{
  const select=event.target.closest("[data-order-assignment]");
  if(!select)return;
  const item=state.orderInstances.find(x=>x.id===select.dataset.orderAssignment);
  if(!item)return;
  item.assignment=select.value||null;
  item.executionHandle=null;
  persistOrderInstances();
  state.planInitialized=false;
  state.monitors=[];
  renderOrderWarehouse();
  renderOrderMonitors();
  if(state.runner?.running) {
    initializeOrderPlan().then(()=>toast(item.assignment?`订单已装配到 ${item.assignment} 区域，并已重新求解全部已装配订单`:"订单已退回仓库，并已重新求解剩余订单")).catch(error=>toast(error.message,true));
  } else {
    toast(item.assignment?`订单已装配到 ${item.assignment} 区域；启动世界时参与统一初始化`:"订单已退回未分配仓库");
  }
});
document.querySelector(".order-warehouse-grid").addEventListener("click",event=>{
  const button=event.target.closest("[data-delete-order]");
  if(!button)return;
  state.orderInstances=state.orderInstances.filter(x=>x.id!==button.dataset.deleteOrder);
  persistOrderInstances();
  state.monitors=state.monitors.filter(x=>x.id!==button.dataset.deleteOrder);
  state.planInitialized=false;
  renderOrderWarehouse();
  renderOrderMonitors();
  if(state.runner?.running)initializeOrderPlan().catch(error=>toast(error.message,true));
});
async function initializeOrderPlan() {
  const assigned=state.orderInstances.filter(item=>item.assignment==="A"||item.assignment==="B");
  state.monitors=assigned.map(item=>({id:item.id,name:item.name,assignment:item.assignment,request:orderRequestFor(item),preview:null,checking:false,error:null,orderInstanceId:item.id}));
  state.planInitialized=true;
  renderOrderMonitors();
  if(assigned.length)await refreshOrderMonitors();
  else $("#monitorStatus").textContent="没有已装配订单；世界仍可启动并持续生产资源";
}
function orderFingerprint(request) {
  return JSON.stringify({type:request.type,lines:[...request.lines].map(x=>({shape:x.type.shape,liquid:x.type.liquid,count:x.count})).sort((a,b)=>JSON.stringify(a).localeCompare(JSON.stringify(b)))});
}
function renderOrderMonitors() {
  const host=$("#orderMonitorList");
  if(!state.monitors.length){host.innerHTML='<div class="empty-state">启动世界时会自动初始化 A/B 区已装配订单；也可在此重新求解。</div>';return;}
  host.innerHTML=state.monitors.map((item,index)=> {
    const p=item.preview;
    const current=p && state.world && p.worldVersion===state.world.version && p.sessionRevision===state.world.sessionRevision;
    const feasible=p?.feasible===true && current;
    const status=item.checking?"检测中":item.error?"求解异常":!p?"尚未检测":!current?"等待最新快照":feasible?"当前可行":"当前不可行";
    const cardClass=item.error?"monitor-error":feasible?"monitor-feasible":current?"monitor-infeasible":p?"monitor-stale":"";
    const statusVariant=item.error?"warning":item.checking||!current?"accent":feasible?"success":"danger";
    return `<article class="monitor-card ${cardClass}">
      <div class="card-top"><div><b>${esc(item.name||("订单 "+(index+1)))}</b><span class="status-pill ${statusVariant}">${status}</span></div><span class="tag">${item.assignment||"?"} 区订单实例</span></div>
      <div class="requirement-list">${item.request.lines.map(line=>`<span>${esc(line.type.shape)} · ${liquidBadge(line.type.liquid)} × ${line.count}</span>`).join("")}</div>
      <div class="monitor-meta">${p?`<span>WorldVersion ${p.worldVersion}</span><span>SessionRevision ${p.sessionRevision}</span><span>Planner Cost ${p.plannerCost}</span>`:"等待检测结果"}</div>
      <p class="monitor-message">${esc(item.error || p?.message || "等待检测结果")}</p>
      <button class="button primary" data-run-monitor="${item.id}" ${!feasible||item.checking?"disabled":""}>重新验证并执行</button>
    </article>`;
  }).join("");
  $("#monitorStatus").textContent=`监视 ${state.monitors.length} 个订单 · 最近检测基于当前快照${state.monitorBusy?" · 正在刷新":""}`;
}
async function refreshOrderMonitors() {
  if(!state.monitors.length)return;
  if(state.monitorBusy){state.monitorRefreshPending=true;return;}
  state.monitorBusy=true;
  state.monitors.forEach(item=>item.checking=true);
  renderOrderMonitors();
  try {
    const maxBatch=state.hostLimits.maxPreviewBatchOrders;
    const results=[];
    let lastResponse=null;
    for(let index=0;index<state.monitors.length;index+=maxBatch) {
      const batch=state.monitors.slice(index, index + maxBatch);
      const response=await api("/api/orders/preview-batch",{method:"POST",body:JSON.stringify({
        orders:batch.map(item=>({orderId:item.id,name:item.name||"",request:item.request}))
      })});
      results.push(...(response.results||[]));
      lastResponse=response;
    }
    const byId=new Map(results.map(result=>[result.orderId,result]));
    for(const item of state.monitors) {
      const result=byId.get(item.id);
      if(!result){item.preview=null;item.error="批量求解结果缺少该订单";continue;}
      item.preview=result.preview;
      item.checkedAt=Date.now();
      item.error=result.error||null;
    }
    if(state.world && lastResponse && (lastResponse.worldVersion!==state.world.version || lastResponse.sessionRevision!==state.world.sessionRevision))
      state.monitorRefreshPending=true;
  } catch(error) {
    for(const item of state.monitors){item.preview=null;item.error=error.message;}
  } finally {
    const needsLatestSnapshot=state.monitorRefreshPending;
    state.monitorRefreshPending=false;
    if(needsLatestSnapshot) {
      try { await loadWorld(false); } catch(error) { toast("同步最新订单快照失败："+error.message,true); }
      state.monitorRefreshPending=false;
    }
    state.monitors.forEach(item=>item.checking=false);
    state.monitorBusy=false;
    renderOrderMonitors();
    if(needsLatestSnapshot) window.setTimeout(refreshOrderMonitors,0);
  }
}
$("#monitorCurrentOrderBtn").addEventListener("click",async()=>{
  try {
    await loadWorld();
    await initializeOrderPlan();
    toast(`已重新求解 ${state.monitors.length} 张已装配订单`);
  } catch(error) { toast(error.message,true); }
});
$("#refreshMonitorsBtn").addEventListener("click",refreshOrderMonitors);
$("#orderMonitorList").addEventListener("click",async event=>{
  const remove=event.target.closest("[data-remove-monitor]"),run=event.target.closest("[data-run-monitor]");
  if(remove){return;}
  if(!run)return;
  const item=state.monitors.find(x=>x.id===run.dataset.runMonitor);if(!item)return;
  run.disabled=true;
  try{
    const fresh=await api("/api/orders/preview",{method:"POST",body:JSON.stringify(item.request)});
    item.preview=fresh;item.checkedAt=Date.now();
    if(!fresh.feasible){renderOrderMonitors();throw new Error("最新库存下订单不可行，未启动执行。");}
    const started=await api("/api/orders/start",{method:"POST",body:JSON.stringify(item.request)});
    const orderInstance=state.orderInstances.find(x=>x.id===item.orderInstanceId);
    if(orderInstance){orderInstance.executionHandle=started.executionHandle.value||started.executionHandle;persistOrderInstances();renderOrderWarehouse();}
    await loadWorld();
    await loadWorldFlowEvents();
    toast("已启动订单 "+(item.name||"")+" Execution："+(started.executionHandle.value||started.executionHandle)+"；资源总览已同步");
  }catch(error){toast(error.message,true);renderOrderMonitors();}
});
function renderPreview() {
  const p=state.preview; if(!p)return;
  $("#previewResult").className="preview-result";
  const requested = new Map();
  for (const line of state.previewRequest?.lines || []) {
    const key = JSON.stringify([line.type.shape, line.type.liquid]);
    const item = requested.get(key) || {...line.type, count:0};
    item.count += line.count;
    requested.set(key, item);
  }
  $("#previewResult").innerHTML=`<div class="preview-head"><span class="status-pill ${p.feasible?"success":"danger"}">${p.feasible?"FEASIBLE":"NOT FEASIBLE"}</span><b>${esc(p.message||"Runtime Preview")}</b></div>
  <h3>订单需求（重复 JarType 已合并）</h3><div class="requirement-list">${[...requested.values()].map(x=>`<span>${esc(x.shape)} · ${liquidBadge(x.liquid)} × ${x.count}</span>`).join("")}</div>
  <div class="preview-metrics"><span>World Version <b>${p.worldVersion}</b></span><span>Session Revision <b>${p.sessionRevision}</b></span><span>Jars <b>${p.totalJars}</b></span><span>Planner Cost <b>${p.plannerCost}</b></span></div>
  <h3>Route</h3><div class="route-line">${(p.route||[]).map(zoneLabel).join(" → ")||"—"}</div>
  <h3>Actions</h3>${(p.actions||[]).map((a,i)=>`<div class="action-row"><b>${i+1}. ${esc(a.kind)}</b><span>${esc(a.description)}</span><small>Planner Cost ${a.plannerCost} · Liquid Cost ${a.liquidCost}</small></div>`).join("")||'<div class="empty-inline">无动作</div>'}
  <h3>资源需求</h3><div class="requirement-list">${(p.jarRequirements||[]).map(x=>`<span>${zoneLabel(x.zone)} · ${esc(x.type.shape)} · ${liquidBadge(x.type.liquid)} × ${x.count}</span>`).join("")}${(p.liquidRequirements||[]).map(x=>`<span>${zoneLabel(x.zone)} · ${liquidLabel(x.type)} × ${x.count}</span>`).join("")}</div>
  <div class="preview-metrics"><span>预计消耗 <b>${p.liquidConsumed}</b></span><span>预计回收 <b>${p.liquidRecovered}</b></span><span>预计转移 <b>${p.liquidTransferred}</b></span></div>`;
}

// ===== Execution 列表与事件查看 =====
async function renderExecutions() {
  try { await loadWorld(); } catch(e) { toast(e.message,true); }
  const executions=state.world?.executions||[];
  $("#executionList").innerHTML=executions.length?executions.map(e=>`<article class="execution-card"><div class="card-top"><b>Execution</b><span class="status-pill ${["Delivered","Aborted","Failed"].includes(e.state)?"":"accent"}">${esc(e.state)}</span></div><code>${esc(e.handle.value||e.handle)}</code><div class="producer-stats"><span>Step Count <b>${e.stepCount}</b></span><span>Event Count <b>${e.eventCount}</b></span><span>Delivered <b>${e.deliveredJars} / ${e.totalJars}</b></span><span>Actual Cost <b>${e.actualCost}</b></span><span>Stage <b>${esc(e.stageName)}</b></span></div><button class="button subtle" data-inspect="${esc(e.handle.value||e.handle)}">查看事件</button><div class="event-detail" id="event-${esc(e.handle.value||e.handle)}"></div>${["Delivered","Aborted","Failed"].includes(e.state)?"":`<button class="button danger subtle" data-abort="${esc(e.handle.value||e.handle)}">终止执行</button>`}</article>`).join(""):'<div class="empty-state">当前没有 Execution。请先在订单规划中 Preview 并 Start。</div>';
}
$("#executionList").addEventListener("click",async(event)=>{
 const inspect=event.target.closest("[data-inspect]"),abort=event.target.closest("[data-abort]");
 try{if(inspect){const r=await api("/api/executions/"+inspect.dataset.inspect);$("#event-"+CSS.escape(inspect.dataset.inspect)).innerHTML=(r.events||[]).map(e=>`<div class="event-row"><b>#${e.sequence} · ${esc(e.kind)} · Stage ${e.stageIndex}</b><span>${esc(e.description)}</span><small>Actual Cost ${e.cost} · Jar Count ${e.jarCount} · Liquid Count ${e.liquidCount} · ${esc(e.fromZone||"—")} → ${esc(e.toZone||"—")}</small>${(e.deliveredJars||[]).length?`<div class="delivered-facts"><b>已交付 Jar 身份</b>${e.deliveredJars.map(j=>`<code>${esc(j.id?.value||j.id)} · ${esc(j.shape)} / ${liquidLabel(j.liquid)}</code>`).join("")}</div>`:""}</div>`).join("")||"暂无事件";}
 if(abort){await api("/api/executions/"+abort.dataset.abort+"/abort",{method:"POST",body:JSON.stringify({reason:"由 V3 World Console 操作者终止"})});await renderExecutions();toast("终止命令已提交");}}
 catch(e){toast(e.message,true);}
});
$("#inspectExecutionsBtn").addEventListener("click",renderExecutions);


// ===== 执行事件时间线与只读回放 =====
function jarIdentityKey(jar) {
  const raw=jar?.id?.value||jar?.id;
  return raw==null?"":String(raw);
}
function buildJarReplay(events) {
  const tracks=new Map();
  for(const event of events.slice().sort((a,b)=>a.sequence-b.sequence)) {
    const facts=new Map();
    for(const jar of event.jars||[]){const id=jarIdentityKey(jar);if(id)facts.set(id,{id,shape:jar.shape,liquid:jar.liquid,kind:"参与/锁定",detail:"事件明确记录 Jar 参与身份"});}
    for(const move of event.jarMoves||[]){const id=jarIdentityKey(move);if(id)facts.set(id,{...(facts.get(id)||{}),id,shape:move.shape,liquid:move.liquid,kind:"区域移动",zone:move.toZone,slot:move.targetIndex,detail:move.fromZone+" ["+move.sourceIndex+"] → "+move.toZone+" ["+move.targetIndex+"]"});}
    for(const change of event.jarChanges||[]){const id=jarIdentityKey(change);if(id)facts.set(id,{...(facts.get(id)||{}),id,shape:change.shapeAfter,liquid:change.liquidAfter,kind:"加工变化",zone:change.zone,slot:change.slotIndex,detail:change.shapeBefore+"/"+liquidLabel(change.liquidBefore)+" → "+change.shapeAfter+"/"+liquidLabel(change.liquidAfter)});}
    for(const jar of event.deliveredJars||[]){const id=jarIdentityKey(jar);if(id)facts.set(id,{...(facts.get(id)||{}),id,shape:jar.shape,liquid:jar.liquid,kind:"交付",zone:event.toZone||null,detail:"事件明确记录交付身份"});}
    for(const [id,fact] of facts){
      if(!tracks.has(id))tracks.set(id,{id,steps:[]});
      const track=tracks.get(id),previous=track.steps.length?track.steps[track.steps.length-1].state:{shape:null,liquid:null,zone:null,slot:null,status:"尚无已知状态"};
      const next={...previous};
      if(fact.shape!=null)next.shape=fact.shape;if(fact.liquid!=null)next.liquid=fact.liquid;
      if(fact.zone!=null)next.zone=fact.zone;if(fact.slot!=null)next.slot=fact.slot;
      next.status=fact.kind==="交付"?"已交付":fact.kind==="区域移动"?"已移动":fact.kind==="加工变化"?"已加工":(next.status==="尚无已知状态"?"已记录参与":next.status);
      track.steps.push({sequence:event.sequence,kind:event.kind,stageIndex:event.stageIndex,description:event.description,fact,state:next});
    }
  }
  return [...tracks.values()].sort((a,b)=>a.id.localeCompare(b.id));
}
function buildExecutionReplay(events) {
  const states=new Map(),liquidTotals=new Map(),frames=[];
  for(const event of events.slice().sort((a,b)=>a.sequence-b.sequence)) {
    const facts=new Map();
    for(const jar of event.jars||[]){const id=jarIdentityKey(jar);if(id)facts.set(id,{id,shape:jar.shape,liquid:jar.liquid,kind:"参与/锁定",detail:"事件记录 Jar 参与身份"});}
    for(const move of event.jarMoves||[]){const id=jarIdentityKey(move);if(id)facts.set(id,{...(facts.get(id)||{}),id,shape:move.shape,liquid:move.liquid,zone:move.toZone,slot:move.targetIndex,kind:"区域移动",detail:move.fromZone+" ["+move.sourceIndex+"] → "+move.toZone+" ["+move.targetIndex+"]"});}
    for(const change of event.jarChanges||[]){const id=jarIdentityKey(change);if(id)facts.set(id,{...(facts.get(id)||{}),id,shape:change.shapeAfter,liquid:change.liquidAfter,zone:change.zone,slot:change.slotIndex,kind:"加工变化",detail:change.shapeBefore+"/"+liquidLabel(change.liquidBefore)+" → "+change.shapeAfter+"/"+liquidLabel(change.liquidAfter)});}
    for(const jar of event.deliveredJars||[]){const id=jarIdentityKey(jar);if(id)facts.set(id,{...(facts.get(id)||{}),id,shape:jar.shape,liquid:jar.liquid,zone:null,slot:null,kind:"交付",detail:"事件记录 Jar 已交付；交付区域未由该事实提供"});}
    for(const [id,fact] of facts){
      const previous=states.get(id)||{id,shape:null,liquid:null,zone:null,slot:null,status:"尚无已知状态",lastEvent:null,detail:"尚无身份事件"};
      const next={...previous};if(fact.shape!=null)next.shape=fact.shape;if(fact.liquid!=null)next.liquid=fact.liquid;
      if(fact.kind==="交付"){next.zone=null;next.slot=null;}
      else {if(fact.zone!=null)next.zone=fact.zone;if(fact.slot!=null)next.slot=fact.slot;}
      next.status=fact.kind==="交付"?"已交付":fact.kind==="区域移动"?"已移动":fact.kind==="加工变化"?"已加工":(next.status==="尚无已知状态"?"已记录参与":next.status);
      next.lastEvent=event.sequence;next.detail=fact.detail;states.set(id,next);
    }
    if(event.liquidMove?.moved>0){
      const type=event.liquidMove.type||"未知";
      liquidTotals.set(type,(liquidTotals.get(type)||0)+event.liquidMove.moved);
    }
    frames.push({sequence:event.sequence,kind:event.kind,stageIndex:event.stageIndex,actionIndex:event.actionIndex??0,actionCount:event.actionCount??0,actionDescription:event.actionDescription||"动作信息未记录",stepStatus:event.stepStatus||null,canRetry:event.canRetry===true,stepChecks:event.stepChecks||[],description:event.description,states:new Map([...states].map(([id,value])=>[id,{...value}])),liquidMove:event.liquidMove||null,jarTransfer:event.jarTransfer||null,liquidReservationChanges:event.liquidReservationChanges||[],liquidTotals:new Map(liquidTotals),fromZone:event.fromZone,toZone:event.toZone});
  }
  return frames;
}
function renderExecutionReplayPanel(handle) {
  const host=document.querySelector('[data-execution-replay="'+CSS.escape(handle)+'"]'),data=state.jarReplayData.get(handle);
  if(!host||!data)return;
  const frames=data.executionFrames||[];
  if(!frames.length){host.innerHTML='<div class="empty-inline">该 Execution 暂无可回放事件。</div>';return;}
  let index=state.executionReplayPositions.get(handle)||0;index=Math.max(0,Math.min(index,frames.length-1));state.executionReplayPositions.set(handle,index);
  const frame=frames[index],playing=state.jarReplayTimer?.handle===handle&&state.jarReplayTimer?.mode==="execution";
  const zoneOrder=["Resource","Main","Secondary","Order"],zoneGroups=new Map(zoneOrder.map(zone=>[zone,[]])),unknown=[],delivered=[];
  for(const item of frame.states.values()){
    if(item.status==="已交付"){delivered.push(item);continue;}
    if(zoneGroups.has(item.zone))zoneGroups.get(item.zone).push(item);else unknown.push(item);
  }
  const historyBoard='<div class="history-flow-heading"><div><b>历史四区资源视图</b><small>仅按该事件帧中明确记录的区域归属显示；未知位置不会被分配到任一区域。</small></div><span>'+[...zoneGroups.values()].reduce((n,x)=>n+x.length,0)+' / '+frame.states.size+' 已定位</span></div>'+
    '<div class="history-flow-board">'+zoneOrder.map((zone,index)=>'<section class="history-flow-zone"><div class="history-flow-zone-head"><div><small>ZONE '+(index+1)+'</small><b>'+zoneLabel(zone)+'</b></div><strong>'+zoneGroups.get(zone).length+'</strong></div><div class="history-flow-jars">'+(zoneGroups.get(zone).map(item=>{const meta=shapeMeta(item.shape);return '<div class="history-flow-jar"><b style="color:'+esc(meta.color)+'">'+esc(meta.symbol)+' '+esc(item.shape||"形状未知")+'</b>'+liquidBadge(item.liquid)+'<code>'+esc(item.id.slice(0,12))+'</code><small>'+(item.slot==null?"槽位未记录":"槽位 "+item.slot)+'</small></div>';}).join("")||'<div class="history-flow-empty">该帧没有可定位 Jar</div>')+'</div></section>').join("")+'</div>'+
    '<div class="history-flow-unlocated">'+(unknown.length?'<div><b>区域未记录</b><span>'+unknown.map(item=>esc(item.id.slice(0,12))+' · '+esc(item.shape||"形状未知")+' · '+liquidBadge(item.liquid)).join("；")+'</span></div>':"")+
    (delivered.length?'<div><b>已交付（交付区域未记录）</b><span>'+delivered.map(item=>esc(item.id.slice(0,12))+' · '+esc(item.shape||"形状未知")+' · '+liquidBadge(item.liquid)).join("；")+'</span></div>':"")+
    (!unknown.length&&!delivered.length?'<small>本帧所有已识别 Jar 均有明确区域记录。</small>':"")+'</div>';
  const liquidMovement=frame.liquidMove
    ? '<div class="execution-resource-event"><div><b>本事件散装液转移</b><span>'+liquidLabel(frame.liquidMove.type)+' · '+fmt(frame.liquidMove.moved)+' 份</span><small>'+esc(frame.fromZone?zoneLabel(frame.fromZone):"来源区域未记录")+' → '+esc(frame.toZone?zoneLabel(frame.toZone):"目标区域未记录")+'</small></div><div><b>本次请求未移动</b><span>'+fmt(frame.liquidMove.remaining)+' 份</span><small>不是区域剩余库存</small></div></div>'
    : '<div class="execution-resource-event"><div><b>本事件散装液转移</b><span>没有液体转移事实</span></div></div>';
  const jarTransfer=frame.jarTransfer
    ? '<div class="execution-transfer-summary"><span>Jar 请求 '+fmt(frame.jarTransfer.requested)+'</span><span>成功移动 '+fmt(frame.jarTransfer.moved)+'</span><span>请求未移动 '+fmt(frame.jarTransfer.remaining)+'</span></div>'
    : '';
  const reservationRows=frame.liquidReservationChanges.map(change=>'<div class="execution-reservation-row"><b>'+esc(zoneLabel(change.zone))+' · '+liquidLabel(change.type)+'</b><span>预留 +'+fmt(change.reserved)+'</span><span>消耗 '+fmt(change.consumed)+'</span><span>释放 '+fmt(change.released)+'</span><span>余额 '+fmt(change.remaining)+'</span></div>').join("");
  const reservationHistory='<div class="execution-liquid-history"><b>本事件液体预留账本</b>'+(reservationRows||'<small>本事件没有预留、消耗或释放事实。</small>')+'<small>预留余额属于该 Execution 在指定区域/液性上的占用量，不是库存量；闸门搬运与预留变化分别记录。</small></div>';
  const liquidCumulative=[...frame.liquidTotals.entries()].map(([type,count])=>'<span>'+liquidLabel(type)+' 累计 '+fmt(count)+' 份</span>').join("")||'<span>尚无已记录的液体转移</span>';
  const liquidHistory='<div class="execution-liquid-history"><b>本 Execution 累计闸门液体转移</b><div>'+liquidCumulative+'</div><small>仅累计事件明确记录的实际移动量，不等于生产总量、库存量或净消耗量。</small></div>';
  const rows=[...frame.states.values()].sort((a,b)=>a.id.localeCompare(b.id)).map(s=>{
    const current=data.currentJarLocations.get(s.id);
    return '<article class="execution-replay-jar"><div class="execution-replay-jar-head"><b>'+esc(s.id.slice(0,16))+'</b><span class="status-pill '+(s.status==="已交付"?"":"accent")+'">'+esc(s.status)+'</span></div><strong>'+esc(s.shape||"形状未知")+' / '+liquidLabel(s.liquid)+'</strong><div class="execution-replay-location"><span>历史：'+esc(s.zone?zoneLabel(s.zone):"区域未记录")+(s.slot==null?"":" · 槽位 "+s.slot)+'</span><span>当前：'+(current?esc(zoneLabel(current.zone)):"当前快照未包含")+'</span></div><small>最近身份事实：'+esc(s.detail)+' · 事件 #'+(s.lastEvent??"—")+'</small></article>';
  }).join("");
  const statusLabel=frame.stepStatus==="Succeeded"?"步骤验证通过":frame.stepStatus==="Failed"?"步骤失败":frame.stepStatus==="Waiting"?"等待工作台": "过程事件";
  const checkRows=frame.stepChecks.map(check=>'<div class="execution-step-check '+(check.passed?'passed':'pending')+'"><b>'+(check.passed?'✓':'!')+' '+esc(check.phase)+' · '+esc(check.code)+'</b><span>预期：'+esc(check.expected)+'</span><span>实际：'+esc(check.actual)+'</span>'+(check.failureReason?'<small>'+esc(check.failureReason)+'</small>':'')+'</div>').join("");
  const checksPanel=frame.stepChecks.length?'<div class="execution-step-checks"><div class="execution-step-checks-head"><b>本动作验证记录</b><span>'+esc(statusLabel)+(frame.canRetry?' · 可等待/重试':'')+'</span></div>'+checkRows+'</div>':"";
  host.innerHTML='<div class="jar-replay-heading"><div><h3>多 Jar 同步执行回放</h3><p>所有 Jar 共用同一个 Execution Sequence 游标；未参与当前事件的 Jar 保持上一已知状态。</p></div><span class="tag">同步 · 只读</span></div>'+
    historyBoard+
    '<div class="execution-replay-event"><b>事件 #'+frame.sequence+' · '+esc(frame.kind)+'</b><span>Stage '+fmt(frame.stageIndex)+'</span><span>'+(frame.actionIndex>=frame.actionCount?'动作已完成 '+fmt(frame.actionCount)+' / '+fmt(frame.actionCount):'动作 '+fmt(frame.actionIndex+1)+' / '+fmt(frame.actionCount))+' · '+esc(frame.actionDescription)+'</span><p>'+esc(frame.description||"无事件描述")+'</p></div>'+checksPanel+
    liquidMovement+jarTransfer+reservationHistory+liquidHistory+
    '<div class="replay-buttons"><button class="button tiny subtle" data-exec-replay-action="first" data-handle="'+esc(handle)+'">起点</button><button class="button tiny subtle" data-exec-replay-action="prev" data-handle="'+esc(handle)+'">上一步</button><button class="button tiny '+(playing?'':'primary')+'" data-exec-replay-action="'+(playing?'pause':'play')+'" data-handle="'+esc(handle)+'">'+(playing?'暂停':'自动播放')+'</button><button class="button tiny subtle" data-exec-replay-action="next" data-handle="'+esc(handle)+'">下一步</button><button class="button tiny subtle" data-exec-replay-action="last" data-handle="'+esc(handle)+'">终点</button></div>'+
    '<input class="jar-replay-range" type="range" min="0" max="'+(frames.length-1)+'" value="'+index+'" data-exec-replay-range="'+esc(handle)+'" aria-label="整个 Execution 同步回放位置">'+
    '<div class="execution-replay-progress"><span>事件 '+(index+1)+' / '+frames.length+'</span><span>'+frame.states.size+' 只已识别 Jar</span></div><div class="execution-replay-grid">'+(rows||'<div class="empty-inline">该事件之前尚未出现可识别的 Jar 身份。</div>')+'</div>';
}
function renderJarReplayPanel(handle) {
  const host=document.querySelector('[data-jar-replay="'+CSS.escape(handle)+'"]'),data=state.jarReplayData.get(handle);
  if(!host||!data)return;
  const tracks=data.tracks;
  if(!tracks.length){host.innerHTML='<div class="empty-inline">事件中没有携带可识别 JarId 的身份事实。</div>';return;}
  let pos=state.jarReplayPositions.get(handle)||{jarId:tracks[0].id,index:0};
  if(!tracks.some(t=>t.id===pos.jarId))pos={jarId:tracks[0].id,index:0};
  const track=tracks.find(t=>t.id===pos.jarId);
  pos.index=Math.max(0,Math.min(pos.index,track.steps.length-1));state.jarReplayPositions.set(handle,pos);
  const step=track.steps[pos.index],s=step.state,current=data.currentJarLocations.get(track.id),playing=state.jarReplayTimer?.handle===handle&&state.jarReplayTimer?.mode==="jar";
  const options=tracks.map(t=>'<option value="'+esc(t.id)+'" '+(t.id===pos.jarId?'selected':'')+'>'+esc(t.id.slice(0,16))+' · '+esc(t.steps[t.steps.length-1].state.shape||"形状未知")+' / '+liquidLabel(t.steps[t.steps.length-1].state.liquid)+' · '+t.steps.length+' 事件</option>').join("");
  host.innerHTML='<div class="jar-replay-heading"><div><h3>单只 Jar 生命周期回放</h3><p>历史状态由本 Execution 的身份事件逐步重建；当前快照位置单独对照，不参与历史状态推演。</p></div><span class="tag">只读回放</span></div>'+
    '<div class="jar-replay-controls"><label>选择 Jar <select data-replay-select="'+esc(handle)+'">'+options+'</select></label><div class="replay-buttons">'+
    '<button class="button tiny subtle" data-replay-action="first" data-handle="'+esc(handle)+'">起点</button><button class="button tiny subtle" data-replay-action="prev" data-handle="'+esc(handle)+'">上一步</button><button class="button tiny '+(playing?'':'primary')+'" data-replay-action="'+(playing?'pause':'play')+'" data-handle="'+esc(handle)+'">'+(playing?'暂停':'自动播放')+'</button><button class="button tiny subtle" data-replay-action="next" data-handle="'+esc(handle)+'">下一步</button><button class="button tiny subtle" data-replay-action="last" data-handle="'+esc(handle)+'">终点</button></div></div>'+
    '<input class="jar-replay-range" type="range" min="0" max="'+(track.steps.length-1)+'" value="'+pos.index+'" data-replay-range="'+esc(handle)+'" aria-label="Jar 历史回放位置">'+
    '<div class="jar-replay-state"><div class="jar-replay-type"><strong>'+esc(s.shape||"形状未知")+' / '+liquidLabel(s.liquid)+'</strong><span class="status-pill accent">'+esc(s.status)+'</span></div>'+
    '<div class="jar-replay-facts"><span>历史回放位置：'+esc(s.zone?zoneLabel(s.zone):"事件未记录")+' · '+(s.slot==null?"槽位未记录":"槽位 "+s.slot)+'</span><span>当前快照位置：'+(current?esc(zoneLabel(current.zone)):"当前快照未包含")+'</span></div>'+
    '<p>'+esc(step.fact.detail)+' · '+esc(step.description||step.kind)+'</p><small>历史事件 #'+step.sequence+' · Stage '+fmt(step.stageIndex)+' · 当前回放步 '+(pos.index+1)+'/'+track.steps.length+'</small></div>';
}
function stopJarReplay(){if(state.jarReplayTimer)window.clearInterval(state.jarReplayTimer.timer);state.jarReplayTimer=null;}
function renderExecutionTimeline(execution,events,currentJarLocations){
  const handle=String(execution.handle?.value||execution.handle),ordered=events.slice().sort((a,b)=>a.sequence-b.sequence),delivered=new Map();
  for(const event of ordered)for(const jar of event.deliveredJars||[]){const id=jarIdentityKey(jar);if(id)delivered.set(id,{jar,event});}
  const tracks=buildJarReplay(ordered),executionFrames=buildExecutionReplay(ordered);state.jarReplayData.set(handle,{tracks,currentJarLocations,executionFrames});
  if(!state.jarReplayPositions.has(handle)||!tracks.some(t=>t.id===state.jarReplayPositions.get(handle).jarId))state.jarReplayPositions.set(handle,{jarId:tracks[0]?.id||"",index:0});
  if(!state.executionReplayPositions.has(handle))state.executionReplayPositions.set(handle,0);
  const identityRows=[...delivered.entries()].map(([id,f])=>{const current=currentJarLocations.get(id);return '<div class="execution-identity-row"><div><b>'+esc(id.slice(0,16))+'</b><small>'+esc(f.jar.shape)+' / '+liquidLabel(f.jar.liquid)+'</small></div><div><span>交付事件 #'+f.event.sequence+' · '+esc(f.event.toZone||"区域未记录")+'</span><strong>'+(current?esc(zoneLabel(current.zone)):"当前快照未包含")+'</strong><small>'+(current?"仍可在当前快照定位":"交付事件已记录；当前快照未定位")+'</small></div></div>';}).join("");
  const timeline=ordered.map(event=>{
    const direction=event.fromZone||event.toZone?(event.fromZone?zoneLabel(event.fromZone):"未记录")+" → "+(event.toZone?zoneLabel(event.toZone):"未记录"):"事件未提供区域变化";
    const facts=[...(event.jars||[]).map(j=>({kind:"参与/锁定",jar:j,detail:"事件携带的 Jar 身份"})),...(event.jarMoves||[]).map(m=>({kind:"区域移动",jar:m,detail:m.fromZone+" ["+m.sourceIndex+"] → "+m.toZone+" ["+m.targetIndex+"]"})),...(event.jarChanges||[]).map(c=>({kind:"加工变化",jar:{id:c.id,shape:c.shapeAfter,liquid:c.liquidAfter},detail:c.shapeBefore+"/"+liquidLabel(c.liquidBefore)+" → "+c.shapeAfter+"/"+liquidLabel(c.liquidAfter)+" · "+c.zone+" 槽位 "+c.slotIndex})),...(event.deliveredJars||[]).map(j=>({kind:"交付",jar:j,detail:"最终交付身份"}))];
    const unique=new Map();for(const f of facts){const id=jarIdentityKey(f.jar);if(id)unique.set(f.kind+":"+id+":"+f.detail,{...f,id});}
    const jars=[...unique.values()].map(f=>'<span class="timeline-jar" title="JarId '+esc(f.id)+'"><b>'+esc(f.kind)+'</b> · '+esc(f.id.slice(0,12))+' · '+esc(f.jar.shape)+' / '+liquidLabel(f.jar.liquid)+' · '+esc(f.detail)+(currentJarLocations.has(f.id)?' · 当前 '+zoneLabel(currentJarLocations.get(f.id).zone):' · 当前快照未定位')+'</span>').join("");
    return '<article class="timeline-event"><div class="timeline-marker"><b>#'+event.sequence+'</b><span>'+esc(event.kind)+'</span></div><div class="timeline-content"><div class="timeline-event-head"><b>Stage '+fmt(event.stageIndex)+'</b><span>'+esc(direction)+'</span></div><p>'+esc(event.description)+'</p><small>Actual Cost '+fmt(event.cost)+' · Jar Count '+fmt(event.jarCount)+' · Liquid Count '+fmt(event.liquidCount)+'</small>'+(jars?'<div class="timeline-jars">'+jars+'</div>':"")+'</div></article>';
  }).join("");
  return '<article class="flow-event-group execution-timeline-group"><div class="card-top"><b>Execution · '+esc(handle.slice(0,16))+'</b><span class="status-pill '+(["Delivered","Aborted","Failed"].includes(execution.state)?"":"accent")+'">'+esc(execution.state)+'</span></div><div class="timeline-summary"><span>'+ordered.length+' 条事件</span><span>'+delivered.size+' 只可识别交付 Jar</span><span>'+tracks.length+' 只可追踪 Jar</span><span>按本 Execution Sequence 正序</span></div><div class="jar-replay-panel" data-jar-replay="'+esc(handle)+'"></div><div class="execution-replay-panel" data-execution-replay="'+esc(handle)+'"></div><div class="execution-timeline">'+(timeline||'<div class="empty-state">该 Execution 没有事件。</div>')+'</div><div class="identity-ledger"><h3>交付 Jar 身份追踪</h3><p>当前所在区域仅在当前 World Snapshot 找到相同 JarId 时显示。</p>'+(identityRows||'<div class="empty-inline">尚无携带 JarId 的 Delivered 事件。</div>')+'</div></article>';
}
async function loadWorldFlowEvents() {
  const host=$("#worldFlowEvents"),button=$("#refreshFlowEventsBtn");
  const readSequence=++state.worldReadSequence;
  button.disabled=true;button.textContent="读取中…";
  try {
    const observation=await api("/api/observations/executions?maxCount=20");
    if(readSequence!==state.worldReadSequence)return;

    const previous=state.world;
    const world=observation.world;
    state.world=world;
    syncSetupStateFromWorld(world, observation.worldOptions);
    state.supply=observation.supply;
    state.sourceLedger=observation.sourceLedger||[];
    const reconciledHandles=reconcileOrderHandles(world);
    if(world.shapeCatalog?.length && !state.shapeCatalogDirty) {
      const authoritativeCatalog=world.shapeCatalog.map(shape=>({...shape}));
      if(JSON.stringify(authoritativeCatalog)!==JSON.stringify(state.shapeCatalog)) {
        state.shapeCatalog=authoritativeCatalog;
        renderShapeCatalogEditor();
      }
    }
    renderWorld();
    renderSupply();
    if(reconciledHandles)renderOrderWarehouse();
    const changed=previous && (previous.version!==world.version || previous.sessionRevision!==world.sessionRevision);
    if(changed)scheduleOrderMonitorRefresh();

    const results=observation.executions||[];
    if(!results.length){host.innerHTML='<div class="empty-state">当前 World Snapshot 中没有 Execution。</div>';return;}
    const currentJarLocations=new Map();
    for(const zone of world.zones||[]) for(const jar of zone.jars||[]) {
      const id=jarIdentityKey(jar);
      if(id)currentJarLocations.set(id,{zone:zone.zone,jar});
    }
    stopJarReplay();state.jarReplayData.clear();
    const snapshotMeta='<div class="timeline-summary"><span>World Version '+fmt(world.version)+'</span><span>Session Revision '+fmt(world.sessionRevision)+'</span><span>同一 Dispatcher 读取时点</span></div>';
    host.innerHTML=snapshotMeta+results.map(({execution,events})=>renderExecutionTimeline(execution,events,currentJarLocations)).join("");
    for(const handle of state.jarReplayData.keys()){renderJarReplayPanel(handle);renderExecutionReplayPanel(handle);}
  } catch(error){host.innerHTML='<div class="empty-state">'+esc(error.message)+'</div>';}
  finally{button.disabled=false;button.textContent="读取执行事件";}
}
$("#refreshFlowEventsBtn").addEventListener("click",loadWorldFlowEvents);

$("#worldFlowEvents").addEventListener("change",event=>{const select=event.target.closest("[data-replay-select]");if(!select)return;const handle=select.dataset.replaySelect;stopJarReplay();state.jarReplayPositions.set(handle,{jarId:select.value,index:0});renderJarReplayPanel(handle);});
$("#worldFlowEvents").addEventListener("change",event=>{const range=event.target.closest("[data-replay-range]");if(!range)return;const pos=state.jarReplayPositions.get(range.dataset.replayRange);if(pos){pos.index=Number(range.value);renderJarReplayPanel(range.dataset.replayRange);}});

$("#worldFlowEvents").addEventListener("change",event=>{const range=event.target.closest("[data-exec-replay-range]");if(!range)return;stopJarReplay();state.executionReplayPositions.set(range.dataset.execReplayRange,Number(range.value));renderExecutionReplayPanel(range.dataset.execReplayRange);});
$("#worldFlowEvents").addEventListener("click",event=>{const button=event.target.closest("[data-exec-replay-action]");if(!button)return;const handle=button.dataset.handle,frames=state.jarReplayData.get(handle)?.executionFrames||[];if(!frames.length)return;let index=state.executionReplayPositions.get(handle)||0;const action=button.dataset.execReplayAction;
if(action==="play"){stopJarReplay();if(index>=frames.length-1)index=0;state.executionReplayPositions.set(handle,index);const timer=window.setInterval(()=>{let next=state.executionReplayPositions.get(handle)||0;if(next>=frames.length-1){stopJarReplay();renderExecutionReplayPanel(handle);return;}state.executionReplayPositions.set(handle,++next);renderExecutionReplayPanel(handle);},900);state.jarReplayTimer={handle,mode:"execution",timer};}
else{if(state.jarReplayTimer?.handle===handle)stopJarReplay();if(action==="first")index=0;if(action==="prev")index=Math.max(0,index-1);if(action==="next")index=Math.min(frames.length-1,index+1);if(action==="last")index=frames.length-1;state.executionReplayPositions.set(handle,index);}renderExecutionReplayPanel(handle);});
$("#worldFlowEvents").addEventListener("click",event=>{const button=event.target.closest("[data-replay-action]");if(!button)return;const handle=button.dataset.handle,pos=state.jarReplayPositions.get(handle),track=state.jarReplayData.get(handle)?.tracks.find(t=>t.id===pos?.jarId);if(!pos||!track)return;const action=button.dataset.replayAction;
if(action==="play"){stopJarReplay();if(pos.index>=track.steps.length-1)pos.index=0;const timer=window.setInterval(()=>{const p=state.jarReplayPositions.get(handle),t=state.jarReplayData.get(handle)?.tracks.find(x=>x.id===p?.jarId);if(!p||!t||p.index>=t.steps.length-1){stopJarReplay();renderJarReplayPanel(handle);return;}p.index++;renderJarReplayPanel(handle);},900);state.jarReplayTimer={handle,mode:"jar",timer};}
else{if(state.jarReplayTimer?.handle===handle)stopJarReplay();if(action==="first")pos.index=0;if(action==="prev")pos.index=Math.max(0,pos.index-1);if(action==="next")pos.index=Math.min(track.steps.length-1,pos.index+1);if(action==="last")pos.index=track.steps.length-1;}renderJarReplayPanel(handle);});




// ===== 调度器操作 =====
$("#tickBtn").addEventListener("click",async()=>{try{const r=await api("/api/scheduler/tick",{method:"POST"});await loadWorld();await loadWorldFlowEvents();$("#schedulerResult").textContent=JSON.stringify(r.tick,null,2);toast("Scheduler Tick 已推进");}catch(e){toast(e.message,true);}});
$("#ticksBtn").addEventListener("click",async()=>{try{const n=Number($("#tickCount").value);if(!Number.isInteger(n)||n<1||n>state.hostLimits.maxSchedulerTicks){toast(`Ticks 必须是 1 到 ${state.hostLimits.maxSchedulerTicks} 的整数`,true);return;}const r=await api("/api/scheduler/ticks/"+n,{method:"POST"});await loadWorld();await loadWorldFlowEvents();$("#schedulerResult").textContent=JSON.stringify(r.ticks,null,2);toast("已推进 "+n+" 个 Scheduler Tick");}catch(e){toast(e.message,true);}});
$("#runIdleBtn").addEventListener("click",async()=>{try{const maxTicks=Number($("#maxTicks").value);if(!Number.isInteger(maxTicks)||maxTicks<1||maxTicks>state.hostLimits.maxRunUntilIdleTicks){toast(`最大 Tick 必须是 1 到 ${state.hostLimits.maxRunUntilIdleTicks} 的整数`,true);return;}const r=await api("/api/scheduler/run-until-idle",{method:"POST",body:JSON.stringify({maxTicks})});await loadWorld();await loadWorldFlowEvents();$("#schedulerResult").textContent=JSON.stringify(r.run,null,2);toast("RunUntilIdle 完成；未推进资源生产");}catch(e){toast(e.message,true);}});


// ===== 世界配置文件导入/导出 =====
function buildWorldConfigDocument() {
  if(!state.world)throw new Error("World Snapshot 尚未读取。");
  if(!state.worldOptions)throw new Error("World 启动配置尚未读取，无法导出配置文件。");
  const options=state.worldOptions;
  const resource=state.world.zones.find(zone=>zone.zone==="Resource");
  const producers=(state.supply?.producers||[]).map(p=>{
    if(p.kind==="Jar") return {kind:"Jar",shape:p.shape??"",liquid:p.liquid,unitsPerInterval:p.unitsPerInterval,intervalCycles:p.intervalCycles,bufferCapacity:p.bufferCapacity,deliveryRate:p.deliveryRate,paused:p.paused};
    return {kind:"Liquid",liquid:p.liquid,unitsPerInterval:p.unitsPerInterval,intervalCycles:p.intervalCycles,bufferCapacity:p.bufferCapacity,deliveryRate:p.deliveryRate,paused:p.paused};
  });
  return {
    format:"JarSystem.V3.WorldConfiguration",schemaVersion:1,savedAt:new Date().toISOString(),
    world:{
      shapeCatalog:(state.world.shapeCatalog||state.shapeCatalog).map(x=>({...x})),
      resourceJarCapacity:resource.jarCapacity,resourceLiquidCapacity:resource.liquidCapacity,
      resourceAcceptedLiquids:[...(options.resourceAcceptedLiquids||[])],
      initialResourceLiquidType:options.initialResourceLiquidType||"Empty",
      initialResourceLiquidCount:Number(options.initialResourceLiquidCount??0)
    },
    workbenches:(state.world.workbenches||[]).map(w=>({
      identity:w.id?.value||w.id,installedAt:w.installedAt||null,
      jarCapacity:w.jarCapacity,liquidCapacity:w.liquidCapacity,
      mainShapes:[...w.mainShapes],extraShapes:[...w.extraShapes],acceptedLiquids:[...w.acceptedLiquids],
      storedLiquidType:w.storedLiquidType,storedLiquidCount:w.storedLiquidCount
    })),
    producers,orders:state.orderInstances.map(x=>({...x,executionHandle:null,lines:x.lines.map(line=>({type:{...line.type},count:line.count}))}))
  };
}
function downloadWorldConfig() {
  try {
    const config=buildWorldConfigDocument(),blob=new Blob([JSON.stringify(config,null,2)],{type:"application/json"});
    const url=URL.createObjectURL(blob),link=document.createElement("a");
    link.href=url;link.download="jarsystem-v3-world-config-"+new Date().toISOString().replace(/[:.]/g,"-")+".json";
    document.body.appendChild(link);link.click();link.remove();window.setTimeout(()=>URL.revokeObjectURL(url),1000);
    $("#configFileStatus").textContent="已导出 "+config.workbenches.length+" 个工作台、"+config.producers.length+" 个生产器、"+config.orders.length+" 个订单实例";
    toast("世界配置文件已保存");
  } catch(error) { toast("保存配置失败："+error.message,true); }
}
function validateWorldConfig(config) {
  if(config?.format!=="JarSystem.V3.WorldConfiguration"||config.schemaVersion!==1)throw new Error("不支持的世界配置文件格式或版本。");
  const world=config.world||{},shapes=world.shapeCatalog;
  if(!Array.isArray(shapes)||!shapes.length)throw new Error("形状目录不能为空。");
  const ids=shapes.map(x=>x.id),names=shapes.map(x=>x.name);
  if(shapes.some(x=>!Number.isInteger(x.id)||x.id<=0||!String(x.name||"").trim()||!String(x.symbol||"").trim())||new Set(ids).size!==ids.length||new Set(names).size!==names.length)throw new Error("形状目录的 ID、名称必须有效且唯一。");
  if(!Number.isInteger(world.resourceJarCapacity)||world.resourceJarCapacity<1||!Number.isInteger(world.resourceLiquidCapacity)||world.resourceLiquidCapacity<1)throw new Error("资源区容量必须是正整数。");
  if(!Array.isArray(world.resourceAcceptedLiquids)||!world.resourceAcceptedLiquids.length||world.resourceAcceptedLiquids.some(x=>!["Yin","Yang"].includes(x)))throw new Error("资源区至少要接受一种合法液性。");
  if(!["Empty","Yin","Yang"].includes(world.initialResourceLiquidType||"Empty")||!Number.isInteger(Number(world.initialResourceLiquidCount||0))||Number(world.initialResourceLiquidCount||0)<0||Number(world.initialResourceLiquidCount||0)>world.resourceLiquidCapacity)throw new Error("初始液体配置无效或超过资源区容量。");
  if(!Array.isArray(config.workbenches)||!Array.isArray(config.producers)||!Array.isArray(config.orders))throw new Error("配置文件缺少工作台、生产器或订单数组。");
  const wbIds=new Set(),slots=new Set();
  for(const wb of config.workbenches) {
    if(!Number.isInteger(wb.jarCapacity)||wb.jarCapacity<1||!Number.isInteger(wb.liquidCapacity)||wb.liquidCapacity<1)throw new Error("工作台容量必须是正整数。");
    if(!Array.isArray(wb.mainShapes)||wb.mainShapes.length<1||wb.mainShapes.length>2||!Array.isArray(wb.extraShapes)||!Array.isArray(wb.acceptedLiquids)||!wb.acceptedLiquids.length)throw new Error("工作台主形状、附加形状或接受液性配置无效。");
    const all=[...wb.mainShapes,...wb.extraShapes];
    if(all.some(x=>!names.includes(x))||new Set(all).size!==all.length)throw new Error("工作台形状必须来自当前目录且不能重复。");
    if(wb.acceptedLiquids.some(x=>!["Yin","Yang"].includes(x))||!["Yin","Yang"].includes(wb.storedLiquidType)||!wb.acceptedLiquids.includes(wb.storedLiquidType)||!Number.isInteger(wb.storedLiquidCount)||wb.storedLiquidCount<0||wb.storedLiquidCount>wb.liquidCapacity)throw new Error("工作台初始液性/数量无效；工作台只能接受阴/阳液。");
    if(wb.identity){if(wbIds.has(wb.identity))throw new Error("工作台身份重复。");wbIds.add(wb.identity);}
    if(wb.installedAt){if(!["Main","Secondary"].includes(wb.installedAt)||slots.has(wb.installedAt))throw new Error("Main/Secondary 每个槽位最多安装一个工作台。");slots.add(wb.installedAt);}
  }
  for(const p of config.producers) {
    if(!["Jar","Liquid"].includes(p.kind)||![p.unitsPerInterval,p.intervalCycles,p.bufferCapacity,p.deliveryRate].every(x=>Number.isInteger(x)&&x>0))throw new Error("生产器速率、周期、缓冲和交付速率必须为正整数。");
    if(p.kind==="Jar"&&(!names.includes(p.shape)||!["Empty","Yin","Yang"].includes(p.liquid)))throw new Error("Jar 生产器形状或液性无效。");
    if(p.kind==="Liquid"&&!["Yin","Yang"].includes(p.liquid))throw new Error("散装液生产器只能生产阴液或阳液。");
  }
  const orderIds=new Set();
  for(const order of config.orders) {
    if(!order.id||orderIds.has(order.id)||!String(order.name||"").trim()||!Array.isArray(order.lines)||!order.lines.length)throw new Error("订单实例身份、名称或需求无效。");
    orderIds.add(order.id);
    if(order.assignment!=null&&!["A","B"].includes(order.assignment))throw new Error("订单区域只能是 A、B 或未分配。");
    const total=order.lines.reduce((n,line)=>n+Number(line.count),0),types=new Set(order.lines.map(line=>JSON.stringify([line.type?.shape,line.type?.liquid])));
    const liquids=new Set(order.lines.map(line=>line.type?.liquid).filter(x=>x==="Yin"||x==="Yang"));
    if(total<1||total>9||types.size!==order.lines.length||liquids.size>1||order.lines.some(line=>!names.includes(line.type?.shape)||!["Empty","Yin","Yang"].includes(line.type?.liquid)||!Number.isInteger(line.count)||line.count<1))throw new Error("订单需求必须是 1–9 只 Jar、类型不重复，且不能阴阳混装。");
  }
}
async function restoreWorldConfig(config) {
  validateWorldConfig(config);
  const world=config.world||{};
  if(state.runner?.running){state.runner=await api("/api/simulation/runner/stop",{method:"POST"});renderWorldRunner();}
  state.monitors=[];
  const options={
    shapeCatalog:world.shapeCatalog,mainWorkbench:null,secondaryWorkbench:null,
    initialResourceLiquidType:world.initialResourceLiquidType||"Empty",
    initialResourceLiquidCount:Number(world.initialResourceLiquidCount||0),
    resourceJarCapacity:Number(world.resourceJarCapacity),resourceLiquidCapacity:Number(world.resourceLiquidCapacity),
    resourceAcceptedLiquids:world.resourceAcceptedLiquids||["Yin","Yang"]
  };
  const recreated=await api("/api/world/recreate",{method:"POST",body:JSON.stringify(options)});
  state.world=recreated.snapshot;
  state.shapeCatalog=world.shapeCatalog.map(x=>({...x}));state.shapeCatalogDirty=false;renderShapeCatalogEditor();
  for(const wb of config.workbenches) {
    const created=await api("/api/workbenches",{method:"POST",body:JSON.stringify({
      jarCapacity:wb.jarCapacity,liquidCapacity:wb.liquidCapacity,mainShapes:wb.mainShapes,extraShapes:wb.extraShapes,
      acceptedLiquids:wb.acceptedLiquids,storedLiquidType:wb.storedLiquidType,storedLiquidCount:wb.storedLiquidCount,
      identity:wb.identity||null
    })});
    if(wb.installedAt)await api("/api/workbenches/attach",{method:"POST",body:JSON.stringify({slot:wb.installedAt,workbenchId:created.workbenchId})});
  }
  const defaults=await api("/api/supply");
  for(const producer of defaults.producers)await api("/api/supply/producers/"+encodeURIComponent(producer.producerId),{method:"DELETE"});
  for(const p of config.producers) {
    let created;
    if(p.kind==="Jar")created=await api("/api/supply/producers/jar",{method:"POST",body:JSON.stringify({shape:p.shape,liquid:p.liquid,unitsPerInterval:p.unitsPerInterval,intervalCycles:p.intervalCycles,bufferCapacity:p.bufferCapacity,deliveryRate:p.deliveryRate})});
    else created=await api("/api/supply/producers/liquid",{method:"POST",body:JSON.stringify({liquid:p.liquid,unitsPerInterval:p.unitsPerInterval,intervalCycles:p.intervalCycles,bufferCapacity:p.bufferCapacity,deliveryRate:p.deliveryRate})});
    if(p.paused)await api("/api/supply/producers/"+encodeURIComponent(created.producerId)+"/pause",{method:"POST",body:JSON.stringify({paused:true})});
  }
  state.orderInstances=config.orders.map(x=>({...x,executionHandle:null,lines:x.lines.map(line=>({type:{...line.type},count:line.count}))}));
  persistOrderInstances();state.planInitialized=false;
  syncSetupFormFromOptions(options);
  await loadWorld();renderOrderWarehouse();renderOrderMonitors();
  $("#configFileStatus").textContent="已读取 "+config.workbenches.length+" 个工作台、"+config.producers.length+" 个生产器、"+config.orders.length+" 个订单实例；库存与执行进度从空世界重新开始";
}
$("#saveWorldConfigBtn").addEventListener("click",downloadWorldConfig);
$("#loadWorldConfigInput").addEventListener("change",async event=>{
  const file=event.target.files?.[0];if(!file)return;
  const button=$("#saveWorldConfigBtn");button.disabled=true;
  try {
    const config=JSON.parse(await file.text());
    validateWorldConfig(config);
    if(!confirm("读取配置将重建空 World，并替换当前工作台、生产器和订单实例。当前库存、执行进度与历史不会恢复。继续吗？"))return;
    await restoreWorldConfig(config);
    toast("世界配置读取完成；请检查装配后启动世界");
  } catch(error) { $("#configFileStatus").textContent="读取失败："+error.message;toast("读取配置失败："+error.message,true); }
  finally {button.disabled=false;event.target.value="";}
});


// ===== 提交观察与启动初始化 =====
async function loadCommits() {
  try {
    const head = await api("/api/commits?afterCommitId=0&maxCount=1");
    const lastCommitId = Number(head.lastCommitId || 0);
    if (!lastCommitId) {
      $("#commitList").innerHTML = '<div class="empty-state">当前没有可读取的 Commit。</div>';
      return;
    }
    const afterCommitId = Math.max(0, lastCommitId - 64);
    const r = await api(`/api/commits?afterCommitId=${afterCommitId}&maxCount=64`);
    const records = (r.records || []).slice().reverse();
    $("#commitList").innerHTML = records.length ? records.map(c => `<article class="commit-card"><div class="card-top"><b>Commit #${c.commitId}</b><span>World Version ${c.worldVersion}</span></div><strong>${esc(c.transition)}</strong><small>ExecutionId ${c.executionId??"—"} · ${c.snapshotCaptureFailed?"快照捕获失败":"快照已捕获"}</small><div class="tag-list">${(c.facts||[]).map(f=>`<span class="tag">${esc(f)}</span>`).join("")}</div></article>`).join("") : '<div class="empty-state">当前没有可读取的 Commit。</div>';
  } catch(e) { toast(e.message, true); }
}
$("#refreshCommitsBtn").addEventListener("click",loadCommits);
$("#refreshBtn").addEventListener("click", async () => {
  try {
    await loadWorld();
    await loadDiagnostics();
    toast("World、Supply 与来源账本已同步");
  } catch(e) { toast(e.message, true); }
});
$("#copySnapshotBtn").addEventListener("click",async()=>{try{await navigator.clipboard.writeText(JSON.stringify(state.world,null,2));toast("Snapshot JSON 已复制");}catch(e){toast("复制失败："+e.message,true);}});

(async()=>{try{
  await loadMeta();
  await loadWorld();
  await pollWorldRunner(true);
  renderOrderWarehouse();
  renderOrderMonitors();
  if(state.runner?.running && state.orderInstances.some(item=>item.assignment==="A"||item.assignment==="B"))
    await initializeOrderPlan();
  window.setInterval(()=>pollWorldRunner(),750);
}catch(e){toast("初始化失败："+e.message,true);}})();
