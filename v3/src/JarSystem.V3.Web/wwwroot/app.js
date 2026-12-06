const $ = (id) => document.getElementById(id);

const MONITOR_KIND = {
  OrderBecameFeasible: "变为可行",
  OrderBecameInfeasible: "变为不可行",
  OrderFulfilled: "订单已交付",
  OrderAborted: "订单已中止",
};

const EXEC_KIND = {
  Locked: "锁定",
  GateOpened: "放闸",
  OperationApplied: "工作台操作",
  Delivered: "交付",
  Aborted: "中止",
  Failed: "失败",
};

let state = null;
let lastSequence = -1;
let playback = null;
let eventKindFilter = "";
let selectedExecutionId = null;
let workbenchTab = "main";
let workbenchDraft = null;
let toastTimer = 0;
let catalog = null;
let libTab = "workbenches";
let libQuery = "";

function esc(value) {
  return String(value ?? "").replace(/[&<>"']/g, (c) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
  }[c]));
}

function showToast(message, error = false) {
  const toast = $("toast");
  toast.textContent = message;
  toast.className = `toast${error ? " error" : ""}`;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toast.classList.add("hidden"), 2800);
}

async function api(path, options = {}) {
  const response = await fetch(path, {
    headers: { "Content-Type": "application/json" },
    ...options,
  });
  const data = await response.json().catch(() => ({}));
  if (!response.ok) {
    throw new Error(data.error || `请求失败（${response.status}）`);
  }
  return data;
}

const getState = () => api("/api/state");
const postState = (path, body) => api(path, {
  method: "POST",
  body: JSON.stringify(body ?? {}),
});

async function run(action) {
  try {
    await action();
  } catch (error) {
    showToast(error.message || String(error), true);
  }
}

/* ---------- playback ---------- */

function stopPlayback() {
  if (playback?.timer) {
    clearTimeout(playback.timer);
  }
  playback = null;
}

function startPlayback(frames) {
  stopPlayback();
  if (!frames || frames.length === 0) {
    render();
    return;
  }
  playback = { frames, index: 0, playing: true, timer: null };
  render();
  schedulePlayback();
}

function schedulePlayback() {
  if (!playback || !playback.playing) {
    return;
  }
  if (playback.index >= playback.frames.length - 1) {
    playback.playing = false;
    render();
    return;
  }
  playback.timer = setTimeout(() => {
    if (!playback) {
      return;
    }
    playback.index = Math.min(playback.index + 1, playback.frames.length - 1);
    render();
    schedulePlayback();
  }, Number($("playSpeed").value));
}

function stepPlayback(delta) {
  if (!playback) {
    return;
  }
  if (playback.timer) {
    clearTimeout(playback.timer);
    playback.timer = null;
  }
  playback.playing = false;
  playback.index = Math.max(0, Math.min(playback.frames.length - 1, playback.index + delta));
  render();
}

function togglePlayback() {
  if (!playback) {
    return;
  }
  if (playback.playing) {
    playback.playing = false;
    if (playback.timer) {
      clearTimeout(playback.timer);
      playback.timer = null;
    }
  } else {
    playback.playing = true;
    if (playback.index >= playback.frames.length - 1) {
      playback.index = 0;
    }
  }
  render();
  schedulePlayback();
}

function endPlayback() {
  if (!playback) {
    return;
  }
  if (playback.timer) {
    clearTimeout(playback.timer);
    playback.timer = null;
  }
  playback.playing = false;
  playback.index = playback.frames.length - 1;
  render();
}

function returnLive() {
  stopPlayback();
  render();
}

/* ---------- render ---------- */

function render() {
  if (!state) {
    return;
  }
  const counters = state.counters;
  const frame = playback?.frames[playback.index] ?? null;
  $("tick").textContent = state.tick;
  $("worldVersion").textContent = frame?.world?.version ?? state.world?.version ?? 0;
  $("counters").innerHTML = [
    `有效 <strong>${counters.valid}</strong>`,
    `归档 <strong>${counters.archived}</strong>`,
    `可行 <strong>${counters.feasible}</strong>`,
    `待执行 <strong>${counters.pending}</strong>`,
  ].join(" · ");
  $("orderSummary").textContent = `${state.orders.length} 张订单 · 可行 ${state.feasible.length}`;
  renderFlow(frame?.world ?? state.world, frame);
  renderScheduler();
  renderOrders();
  renderEvents();
  renderExecution();
  renderHistory();
  renderPlaybackBar();
  renderPresets();
}

function renderLive() {
  if (!state) {
    return;
  }
  const counters = state.counters;
  const frame = playback?.frames[playback.index] ?? null;
  $("tick").textContent = state.tick;
  $("worldVersion").textContent = frame?.world?.version ?? state.world?.version ?? 0;
  $("counters").innerHTML = [
    `有效 <strong>${counters.valid}</strong>`,
    `归档 <strong>${counters.archived}</strong>`,
    `可行 <strong>${counters.feasible}</strong>`,
    `待执行 <strong>${counters.pending}</strong>`,
  ].join(" · ");
  $("orderSummary").textContent = `${state.orders.length} 张订单 · 可行 ${state.feasible.length}`;
  renderFlow(frame?.world ?? state.world, frame);
  renderScheduler();
  renderOrders();
  renderEvents();
  renderExecution();
  renderHistory();
  renderPlaybackBar();
}

function renderFlow(world, frame) {
  const event = frame?.event ?? null;
  const readOnly = Boolean(frame);
  const byId = Object.fromEntries(world.zones.map((zone) => [zone.id, zone]));
  const commitInfo = frame?.commitId
    ? `<div class="commitObservation">
        <b>World Commit #${frame.commitId}</b> · ${esc(frame.kind || "Transition")}
        · V3 Tick ${frame.tick} · World v${frame.worldVersion ?? frame.world.version}
        · Execution ${frame.executionId ?? "—"}
        <div>事实：${(frame.facts ?? []).map(esc).join("、") || "无独立事实"}</div>
        ${frame.snapshotCaptureFailed ? '<strong class="bad">快照捕获失败：此帧不能用于验证资源状态</strong>' : '<span>提交后快照 · 只读观察</span>'}
      </div>`
    : "";
  $("flow").innerHTML = `
    ${commitInfo}
    <div class="flowTop">
      ${zoneCard(byId.resource, event, readOnly)}
      <div class="flowArrow">→</div>
      ${zoneCard(byId.main, event, readOnly)}
    </div>
    <div class="flowBranch">
      <div class="branchB">
        <div class="flowArrow">→</div>
        ${zoneCard(byId.secondary, event, readOnly)}
      </div>
      <div class="branchA"><span class="routeLabel">A 直达</span></div>
      <div class="flowArrow">→</div>
      ${zoneCard(byId.order, event, readOnly)}
    </div>
    <p class="flowHintLine">${readOnly ? "历史提交快照仅供验证；世界时间与当前状态不会回退。" : "区自己接受/传递，一次一只 jar 或一份散装液；订单的“闸门”只是路径上一段多次单件转移的称呼。"}</p>`;
}

function zoneCard(zone, event, readOnly = false) {
  if (!zone) {
    return "";
  }
  const pulse = event && (event.from === zone.name || event.to === zone.name) ? " pulse" : "";
  const jars = zone.jars.length
    ? zone.jars.map((jar, index) => jarChip(zone, jar, index, readOnly)).join("")
    : '<span class="empty">空</span>';
  const liquidStocks = (zone.liquidStocks ?? []).filter(stock => stock.count > 0 || stock.reservedCount > 0);
  const liquid = liquidStocks.length
    ? liquidStocks.map(stock => `<span class="liquidBadge" title="可用 ${stock.availableCount} · 预留 ${stock.reservedCount}">${esc(stock.type)} × ${stock.count}</span>`).join("")
    : zone.liquidCount > 0
      ? `<span class="liquidBadge">${esc(zone.liquidType)} × ${zone.liquidCount}</span>`
      : "";
  const reserved = liquidStocks.length === 0 && zone.reservedLiquidCount > 0
    ? `<span class="liquidBadge reserved">预留 ${zone.reservedLiquidCount}</span>`
    : "";
  return `<article class="zone${pulse}">
    <header class="zoneHead"><span class="zoneName">${esc(zone.name)}</span>${liquid}${reserved}<span class="zoneMeta">v${zone.version} · ${zone.jars.length} jar</span></header>
    <div class="jars">${jars}</div>
    ${zone.workbench ? workbenchSummary(zone.workbench) : ""}
  </article>`;
}

function jarChip(zone, jar, index, readOnly = false) {
  const occupied = jar.executionId !== null;
  const label = jar.shape + (jar.liquid !== "空" ? `·${jar.liquid}` : "");
  const title = readOnly ? "历史快照，只读观察" : occupied ? `执行 #${jar.executionId} 占用` : "点击移除";
  const content = `${esc(label)}<span class="pos">#${index}</span>${occupied ? `<span class="occ">e${jar.executionId}</span>` : ""}`;
  return readOnly
    ? `<span class="jar${occupied ? " occupied" : ""}" title="${esc(title)}">${content}</span>`
    : `<button type="button" class="jar${occupied ? " occupied" : ""}" title="${esc(title)}" onclick="removeJar('${esc(zone.id)}', ${index})">${content}</button>`;
}

function workbenchSummary(wb) {
  return `<div class="wb">
    <div>主 ${esc(wb.mainShapes.join(" / "))} · 附加 ${esc(wb.extraShapes.join(" / ") || "—")}</div>
    <div>可接 ${esc(wb.acceptedLiquids.join(" / "))} · 存量 ${esc(wb.storedLiquidType)} × ${wb.storedLiquidCount}</div>
    <div>容量 jar ${wb.jarCapacity} · 液 ${wb.liquidCapacity}</div>
  </div>`;
}

function renderScheduler() {
  const tick = state.scheduler;
  if (!tick) {
    $("scheduler").innerHTML = '<p class="empty">推进一个刻度后，这里显示 Scheduler 的真实结果。</p>';
    return;
  }
  const steps = tick.steps ?? [];
  const blocked = tick.blocked
    ? `<div class="schedBlocked">阻塞：${esc((tick.blockReasons ?? []).join("；") || "无原因")}</div>`
    : '<div class="schedOk">本轮无阻塞</div>';
  $("scheduler").innerHTML = `
    <div class="schedStats">
      <span>事件 <strong>${tick.events}</strong></span>
      <span>等待 <strong>${tick.waiting}</strong></span>
      <span title="Pumped 表示本轮尝试泵送工作台队首的次数，不是成功执行次数">泵送尝试 <strong>${tick.pumped}</strong></span>
      <span class="${tick.blocked ? "bad" : "ok"}">${tick.blocked ? "Blocked" : "Progressed"}</span>
    </div>
    ${blocked}
    <div class="schedSteps">${steps.length ? steps.map((step) => (
      `<div class="schedStep">
        <span class="orderRef">E#${step.executionId}</span>
        <span>${esc(step.before)} → ${esc(step.after)}</span>
        <span class="schedEventCount" title="EventCount 是该执行实例的累计事件数，不是本轮新增事件数">${step.advanced ? "推进" : "未推进"} · 累计事件 ${step.eventCount}</span>
        <span class="desc">${esc(step.description ?? "")}</span>
      </div>`
    )).join("") : '<span class="empty">本轮没有活跃执行。</span>'}</div>`;
}

function eventDetail(event) {
  const jars = event.jars ?? [];
  const moves = event.jarMoves ?? [];
  const changes = event.jarChanges ?? [];
  const liquid = event.liquidMove;
  const transfer = event.jarTransfer;
  const blocks = [];
  if (jars.length) {
    blocks.push(`<div class="detailGroup"><b>事件 jar 快照</b>${jars.map((jar) => (
      `<div class="detailLine">${esc(jar.shape)}${jar.liquid !== "空" ? `·${esc(jar.liquid)}` : ""}${jar.executionId !== null ? ` · e${jar.executionId}` : ""}</div>`
    )).join("")}</div>`);
  }
  if (moves.length) {
    blocks.push(`<div class="detailGroup"><b>Jar 移动</b>${moves.map((move) => (
      `<div class="detailLine">${esc(move.shape)}${move.liquid !== "空" ? `·${esc(move.liquid)}` : ""} · #${move.sourceIndex} → #${move.targetIndex}</div>`
    )).join("")}</div>`);
  }
  if (changes.length) {
    blocks.push(`<div class="detailGroup"><b>Jar 改写</b>${changes.map((change) => (
      `<div class="detailLine">${esc(change.zone)} · 槽 ${change.slotIndex}：${esc(change.beforeShape)}${change.beforeLiquid !== "空" ? `·${esc(change.beforeLiquid)}` : ""} → ${esc(change.afterShape)}${change.afterLiquid !== "空" ? `·${esc(change.afterLiquid)}` : ""}</div>`
    )).join("")}</div>`);
  }
  if (liquid) {
    blocks.push(`<div class="detailGroup"><b>液体</b><div class="detailLine">${esc(liquid.type)} · 移动 ${liquid.moved} · 剩余 ${liquid.remaining}</div></div>`);
  }
  if (transfer) {
    blocks.push(`<div class="detailGroup"><b>路径载荷</b><div class="detailLine">请求 ${transfer.requested} · 移动 ${transfer.moved} · 剩余 ${transfer.remaining}</div></div>`);
  }
  if (!blocks.length) {
    blocks.push('<div class="detailLine empty">该事件没有载荷明细。</div>');
  }
  return `<div class="eventDetailBody">
    <div class="eventMeta">执行 #${event.executionId ?? "?"} · 阶段 S${event.stageIndex} · 代价 ${event.cost} · 记录 #${event.sequence} · schema v${event.schemaVersion}</div>
    ${blocks.join("")}
  </div>`;
}

function startTickPlayback() {
  if (!state?.frames?.length) {
    showToast("先推进一个刻度，才有可回放的帧。");
    return;
  }
  startPlayback(state.frames);
}

function renderOrders() {
  $("orders").innerHTML = state.orders.map((order) => {
    const execution = order.execution;
    const canRun = order.status === "Created" && order.feasible && !execution;
    const done = order.status === "Delivery" || order.status === "Aborted";
    const demand = order.demand.map((item) => (
      `<span class="demand">${esc(item.shape)}${item.liquid !== "空" ? "·" + esc(item.liquid) : ""} ×${item.count}</span>`
    )).join("");
    const missing = order.missing.length ? `缺口：${esc(order.missing.join("；"))}` : "无缺口";
    const exec = execution
      ? `<div class="execMini">
          <div class="execMiniHead"><span class="statusDot"></span>${esc(execution.statusText)} · ${esc(execution.stageName)}（S${execution.stageIndex}）${execution.stageOk ? "" : " · 阶段检查失败"}</div>
          <div class="execEvents">${execution.events.slice(-4).map((event) => (
            `<div class="execEvent"><span class="tick">#${event.sequence}</span><span class="kind">${esc(EXEC_KIND[event.kind] || event.kind)}</span><span class="desc">${esc(event.description)}</span></div>`
          )).join("") || '<span class="empty">尚无事件，点“推进刻度”。</span>'}</div>
        </div>`
      : "";
    return `<article class="orderCard${canRun ? " feasible" : ""}${done ? " done" : ""}" data-status="${esc(order.status)}">
      <header><span class="orderTitle">#${order.index} · ${esc(order.type)}</span><span class="status ${esc(order.status)}">${esc(order.statusText)}</span></header>
      <div class="demandList">${demand}</div>
      <div class="orderMeta">${missing}<br>来源：${esc(order.sources.join("、") || "—")} · 终点${order.canFitAtEnd ? "放得下" : "放不下"}</div>
      ${exec}
      <div class="orderActions">
        <button type="button" class="primary small" ${canRun ? "" : "disabled"} onclick="selectOrder(${order.index})">执行</button>
        <button type="button" class="ghost small" onclick="removeOrder(${order.index})">删除</button>
      </div>
    </article>`;
  }).join("");
}

function renderHistory() {
  const history = state.history ?? [];
  $("history").innerHTML = history.length === 0
    ? '<p class="empty">还没有归档记录。订单交付或中止后会出现在这里。</p>'
    : history.slice().reverse().map((entry) => (
      `<div class="historyRow">
        <div class="historyHeadLine"><span class="orderRef">#${entry.orderIndex} · ${esc(entry.orderType)}</span><span class="status ${esc(entry.status)}">${esc(entry.statusText)}</span></div>
        <div class="historyMeta">t${entry.startedTick} → t${entry.finishedTick} · ${esc(entry.stageName)} · ${entry.events.length} 个事件</div>
        <button type="button" class="ghost small" data-history-delete="${entry.index}">删除记录</button>
      </div>`
    )).join("");
}

function renderEvents() {
  $("events").innerHTML = state.events.length === 0
    ? '<p class="empty">还没有事件。</p>'
    : state.events.slice(-40).reverse().map((event) => (
      `<div class="eventRow"><span class="tick">t${event.tick}</span><span>${esc(MONITOR_KIND[event.kind] || event.kind)}</span><span class="orderRef">#${event.orderIndex}</span></div>`
    )).join("");
}

function renderExecution() {
  const withExecution = state.orders.filter((order) => order.execution);
  if (!withExecution.length) {
    $("execution").innerHTML = '<p class="empty">还没有执行。订单执行后，当前步骤与事件会在这里逐条出现。</p>';
    return;
  }
  const selected = withExecution.find((order) =>
    order.execution.executionId !== null && order.execution.executionId === selectedExecutionId);
  const active = withExecution.find((order) =>
    order.status !== "Delivery" && order.status !== "Aborted");
  const any = selected ?? active ?? withExecution[withExecution.length - 1];
  const execution = any.execution;
  if (execution.executionId !== null) {
    selectedExecutionId = execution.executionId;
  }
  const switcher = withExecution.length > 1
    ? `<select class="quickSelect executionPick" onchange="setExecutionSelection(this.value)" title="切换执行实例">
        ${withExecution.map((order) => {
          const exec = order.execution;
          const value = exec.executionId ?? `order-${order.index}`;
          return `<option value="${value}" ${exec === execution ? "selected" : ""}>E#${exec.executionId ?? "?"} · 订单 #${order.index}</option>`;
        }).join("")}
      </select>`
    : "";
  const kinds = [...new Set(execution.events.map((event) => event.kind))];
  const filter = `<select class="quickSelect eventFilter" onchange="setEventFilter(this.value)" title="事件筛选">
      <option value="">全部事件</option>
      ${kinds.map((kind) => `<option value="${esc(kind)}" ${eventKindFilter === kind ? "selected" : ""}>${esc(EXEC_KIND[kind] || kind)}</option>`).join("")}
    </select>`;
  const head = `<div class="executionHead"><span>订单 #${any.index} · ${esc(execution.statusText)} · E#${execution.executionId ?? "?"}</span><span class="badge ${execution.state === "Delivered" ? "ok" : execution.state === "Aborted" ? "bad" : ""}">${esc(execution.stageName)}（S${execution.stageIndex}）</span></div>
    <div class="executionMeta">${execution.stepCount} 步 · ${execution.eventCount} 累计事件 · 锁定 ${execution.lockedJars.length} jar · 观察错误 ${execution.observerErrors.length}
      ${switcher}
      ${filter}
      <button type="button" class="ghost small" onclick="startTickPlayback()" title="按提交顺序查看每次状态提交后的快照；只读观察，不会倒退世界时间">查看提交过程</button></div>`;
  const visible = eventKindFilter
    ? execution.events.filter((event) => event.kind === eventKindFilter)
    : execution.events;
  const rows = visible.map((event) => {
    const move = event.from ? `<span class="move">${esc(event.from)} → ${esc(event.to ?? "")}</span>` : "";
    return `<details class="eventRow">
      <summary><span class="tick">#${event.sequence}</span><span class="stage">S${event.stageIndex}</span><span class="kind">${esc(EXEC_KIND[event.kind] || event.kind)}</span><span class="desc">${esc(event.description)}</span>${move}</summary>
      ${eventDetail(event)}
    </details>`;
  }).join("");
  $("execution").innerHTML = head + `<div class="eventLog">${rows || '<span class="empty">该筛选下没有事件。</span>'}</div>`;
}

function setEventFilter(kind) {
  eventKindFilter = kind;
  renderExecution();
}

function setExecutionSelection(value) {
  selectedExecutionId = value.startsWith("order-") ? null : Number(value);
  eventKindFilter = "";
  renderExecution();
}

function renderPlaybackBar() {
  const bar = $("playbackBar");
  if (!playback) {
    bar.classList.add("hidden");
    $("flowHint").textContent = "当前世界";
    return;
  }
  bar.classList.remove("hidden");
  const frame = playback.frames[playback.index];
  $("playbackStep").textContent = frame.commitId
    ? `第 ${playback.index + 1}/${playback.frames.length} 条 · Commit #${frame.commitId} · V3 Tick ${frame.tick} · ${frame.kind} · World v${frame.worldVersion ?? frame.world.version}`
    : `第 ${playback.index + 1}/${playback.frames.length} 条 · ${frame.label}`;
  $("flowHint").textContent = "历史观察（只读）";
  bar.querySelector('[data-play="toggle"]').textContent = playback.playing ? "暂停" : "播放";
}

function renderPresets() {
  $("presets").innerHTML = state.presets.length === 0
    ? '<li class="empty">还没有保存的场景</li>'
    : state.presets.map((preset) => (
      `<li><span class="presetName">${esc(preset.name)}</span><span class="presetActions"><button type="button" class="ghost small" data-load="${esc(preset.name)}">载入</button><button type="button" class="ghost small" data-delete="${esc(preset.name)}">删除</button></span></li>`
    )).join("");
}

/* ---------- component library ---------- */

const LIB_KIND = {
  mainShapes: "主形",
  extraShapes: "附加",
  liquids: "液性",
  stored: "存量",
  capacity: "容量",
  jarBundle: "资源组",
};

const LIB_TAB_LABEL = {
  workbenches: "工作台",
  orders: "订单",
  orderTemplates: "订单模板",
  accessories: "配件",
  scenarios: "场景",
};

const TIER_LABEL = { low: "低级", mid: "中级", high: "高级" };
const POLARITY_LABEL = { neutral: "中性", positive: "阳性", negative: "阴性" };

async function loadCatalog() {
  catalog = await api("/api/catalog");
  const quick = $("quickScenario");
  quick.innerHTML = '<option value="">快速场景…</option>' + catalog.scenarios
    .map((scenario) => `<option value="${esc(scenario.id)}">${esc(scenario.name)}</option>`)
    .join("");
}

function openLibrary(tab = "workbenches") {
  libTab = tab;
  libQuery = "";
  $("libSearch").value = "";
  $("libraryModal").classList.remove("hidden");
  renderLibrary();
}

function closeLibrary() {
  $("libraryModal").classList.add("hidden");
}

function renderLibrary() {
  if (!catalog) {
    $("libBody").innerHTML = '<p class="empty">组件库还在加载…</p>';
    return;
  }
  $("libTabs").querySelectorAll("[data-lib]").forEach((button) => {
    button.classList.toggle("active", button.dataset.lib === libTab);
  });
  const query = libQuery.trim().toLowerCase();
  const items = catalog[libTab] ?? [];
  const filtered = items.filter((item) => {
    if (!query) {
      return true;
    }
    return [item.name, item.description, ...(item.tags ?? [])]
      .join(" ").toLowerCase().includes(query);
  });
  $("libBody").innerHTML = filtered.length === 0
    ? '<p class="empty">没有匹配项。</p>'
    : filtered.map((item) => libraryCard(item)).join("");
}

function libraryCard(item) {
  const tags = (item.tags ?? []).map((tag) => `<span class="tag">${esc(tag)}</span>`).join("");
  let meta = "";
  let actions = "";
  if (libTab === "workbenches") {
    const config = item.config;
    meta = `主 ${esc(config.mainShapes.join("/"))} · 附加 ${esc(config.extraShapes.join("/") || "—")} · 指 ${esc(config.acceptedLiquids.join("/"))} · 存量 ${esc(config.storedLiquidType)}×${config.storedLiquidCount} · 容量 ${config.jarCapacity}/${config.liquidCapacity}`;
    actions = `<button type="button" class="ghost small" data-wb-target="main" data-lib-id="${esc(item.id)}">填入主台</button>
      <button type="button" class="ghost small" data-wb-target="secondary" data-lib-id="${esc(item.id)}">填入从台</button>`;
  } else if (libTab === "orders") {
    meta = `${esc(item.config.type)} · ${item.config.demand.map((d) => `${esc(d.shape)}${d.liquid !== "空" ? "." + esc(d.liquid) : ""}×${d.count}`).join(" + ")}`;
    actions = `<button type="button" class="primary small" data-order-preset="${esc(item.id)}">填入订单</button>`;
  } else if (libTab === "orderTemplates") {
    meta = `${esc(TIER_LABEL[item.tier] ?? item.tier)} · 总数 ${item.total} · 主形 ${esc(item.shape)} · 液性 ${esc(item.liquid)} · ${esc(POLARITY_LABEL[item.polarity] ?? item.polarity)}<br>${item.demand.map((d) => `${esc(d.shape)}${d.liquid !== "空" ? "." + esc(d.liquid) : ""}×${d.count}`).join(" + ")}`;
    actions = `<button type="button" class="primary small" data-order-template="${esc(item.id)}">填入需求</button>`;
  } else if (libTab === "accessories") {
    meta = `${esc(LIB_KIND[item.kind] ?? item.kind)} · ${esc(item.values.join(" / "))}`;
    actions = `<button type="button" class="primary small" data-accessory="${esc(item.id)}">使用</button>`;
  } else {
    meta = `${item.orders.length} 张订单 · ${item.world.jars.length} 个初始 jar`;
    actions = `<button type="button" class="primary small" data-scenario="${esc(item.id)}">一键载入</button>`;
  }
  return `<article class="libCard">
    <div class="libCardHead"><h4>${esc(item.name)}</h4><span class="libKind">${esc(LIB_TAB_LABEL[libTab] ?? libTab)}</span></div>
    <p>${esc(item.description)}</p>
    <div class="libMeta">${meta}</div>
    <div class="libTags">${tags}</div>
    <div class="libActions">${actions}</div>
  </article>`;
}

function applyWorkbenchPreset(id, target) {
  const preset = catalog?.workbenches.find((item) => item.id === id);
  if (!preset) {
    return;
  }
  if (!workbenchDraft) {
    syncDrafts();
  }
  workbenchDraft[target] = cloneConfig(preset.config);
  workbenchTab = target;
  populateWorkbenchForm();
  closeLibrary();
  showToast(`已填入${target === "main" ? "主" : "从"}工作台，点“应用世界”生效。`);
}

function applyOrderPreset(id) {
  const preset = catalog?.orders.find((item) => item.id === id);
  if (!preset) {
    return;
  }
  $("orderType").value = preset.config.type;
  $("demandRows").innerHTML = "";
  for (const demand of preset.config.demand) {
    addDemandRow(demand.shape, demand.liquid, demand.count);
  }
  closeLibrary();
  showToast("订单需求已填入，点“创建订单”。");
}

function applyOrderTemplate(id) {
  const template = catalog?.orderTemplates.find((item) => item.id === id);
  if (!template) {
    return;
  }
  $("demandRows").innerHTML = "";
  for (const demand of template.demand) {
    addDemandRow(demand.shape, demand.liquid, demand.count);
  }
  closeLibrary();
  showToast(`订单模板 ${template.id} 已填入，选择 A/B 路线后点“创建订单”。`);
}

async function applyAccessory(id) {
  const accessory = catalog?.accessories.find((item) => item.id === id);
  if (!accessory) {
    return;
  }
  if (accessory.kind === "jarBundle") {
    await run(async () => {
      for (const value of accessory.values) {
        const [shape, liquid = "空"] = value.split(":");
        await applyResponse(await postState("/api/place", {
          zone: "resource",
          shape,
          liquid,
          count: 1,
        }));
      }
      closeLibrary();
      showToast("资源组已放入资源区。");
    });
    return;
  }
  if (!workbenchDraft) {
    syncDrafts();
  }
  const config = workbenchDraft[workbenchTab];
  if (!config) {
    return;
  }
  switch (accessory.kind) {
    case "mainShapes":
    case "extraShapes":
      config[accessory.kind] = [...new Set([...config[accessory.kind], ...accessory.values])];
      break;
    case "liquids":
      config.acceptedLiquids = [...accessory.values];
      break;
    case "stored":
      config.storedLiquidType = accessory.values[0];
      config.storedLiquidCount = Number(accessory.values[1]) || 0;
      break;
    case "capacity":
      config.jarCapacity = Number(accessory.values[0]) || 1;
      config.liquidCapacity = Number(accessory.values[1]) || 0;
      break;
    default:
      return;
  }
  populateWorkbenchForm();
  closeLibrary();
  showToast("配件已填入当前工作台草稿，点“应用世界”生效。");
}

async function applyScenario(id) {
  if (!id) {
    return;
  }
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState(`/api/catalog/scenarios/${encodeURIComponent(id)}`));
    workbenchDraft = null;
    syncDrafts();
    closeLibrary();
    showToast("场景已载入。");
  });
}

/* ---------- workbench editor ---------- */

function cloneConfig(config) {
  return JSON.parse(JSON.stringify(config));
}

function splitShapes(value) {
  return value.split(/[,，]/).map((part) => part.trim()).filter(Boolean);
}

function syncDrafts() {
  if (!state) {
    return;
  }
  if (!workbenchDraft) {
    workbenchDraft = {
      main: cloneConfig(state.worldConfig.main),
      secondary: cloneConfig(state.worldConfig.secondary),
    };
  }
  populateWorkbenchForm();
}

function saveCurrentDraft() {
  if (workbenchDraft) {
    workbenchDraft[workbenchTab] = readWorkbenchForm();
  }
}

function readWorkbenchForm() {
  const form = $("wbForm");
  return {
    mainShapes: splitShapes(form.elements.mainShapes.value),
    extraShapes: splitShapes(form.elements.extraShapes.value),
    acceptedLiquids: [...form.querySelectorAll('input[name="accepted"]:checked')].map((box) => box.value),
    storedLiquidType: form.elements.storedType.value,
    storedLiquidCount: Number(form.elements.storedCount.value) || 0,
    jarCapacity: Number(form.elements.jarCapacity.value) || 1,
    liquidCapacity: Number(form.elements.liquidCapacity.value) || 0,
  };
}

function populateWorkbenchForm() {
  if (!workbenchDraft) {
    return;
  }
  const config = workbenchDraft[workbenchTab];
  if (!config) {
    return;
  }
  const form = $("wbForm");
  form.elements.mainShapes.value = config.mainShapes.join(",");
  form.elements.extraShapes.value = config.extraShapes.join(",");
  form.elements.storedType.value = config.storedLiquidType;
  form.elements.storedCount.value = config.storedLiquidCount;
  form.elements.jarCapacity.value = config.jarCapacity;
  form.elements.liquidCapacity.value = config.liquidCapacity;
  form.querySelectorAll('input[name="accepted"]').forEach((box) => {
    box.checked = config.acceptedLiquids.includes(box.value);
  });
  updateTabButtons();
}

function updateTabButtons() {
  $("wbTabs").querySelectorAll("button").forEach((button) => {
    button.classList.toggle("active", button.dataset.wb === workbenchTab);
  });
}

/* ---------- actions ---------- */

async function tick() {
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/tick"));
  });
}

async function resetScene() {
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/reset"));
    workbenchDraft = null;
    syncDrafts();
  });
}

async function applyWorld(event) {
  event.preventDefault();
  if (!workbenchDraft) {
    return;
  }
  saveCurrentDraft();
  const config = {
    main: workbenchDraft.main,
    secondary: workbenchDraft.secondary,
    jars: state.worldConfig.jars,
  };
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/world", config));
    workbenchDraft = null;
    syncDrafts();
    showToast("世界已应用。");
  });
}

async function selectOrder(index) {
  stopPlayback();
  await run(async () => {
    const result = await postState(`/api/select/${index}`);
    await applyResponse(result.state);
    if (!result.ok) {
      showToast("订单不可执行：不可行、已有执行，或资源不足。", true);
      return;
    }
    showToast("已锁定资源，点“推进刻度”继续。");
  });
}

async function clearHistory() {
  await run(async () => {
    await applyResponse(await postState("/api/history/clear"));
    showToast("历史记录已清空。");
  });
}

async function deleteHistory(index) {
  await run(async () => {
    await applyResponse(await api(`/api/history/${index}`, { method: "DELETE" }));
    showToast("历史记录已删除。");
  });
}

async function removeOrder(index) {
  stopPlayback();
  await run(async () => {
    await applyResponse(await api(`/api/orders/${index}`, { method: "DELETE" }));
    showToast("订单已删除。");
  });
}

async function placeJar() {
  const shape = $("placeShape").value.trim();
  if (!shape) {
    showToast("形状不能为空。", true);
    return;
  }
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/place", {
      zone: $("placeZone").value,
      shape,
      liquid: $("placeLiquid").value,
      count: Number($("placeCount").value) || 1,
    }));
    showToast("已放入。");
  });
}

async function removeJar(zone, index) {
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/remove", { zone, index }));
  });
}

async function savePreset() {
  const name = $("presetName").value.trim();
  if (!name) {
    showToast("场景名不能为空。", true);
    return;
  }
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/presets", { name }));
    showToast("场景已保存。");
  });
}

async function loadPreset(name) {
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState(`/api/presets/${encodeURIComponent(name)}/load`));
    workbenchDraft = null;
    syncDrafts();
    showToast("场景已载入。");
  });
}

async function deletePreset(name) {
  stopPlayback();
  await run(async () => {
    await applyResponse(await api(`/api/presets/${encodeURIComponent(name)}`, { method: "DELETE" }));
    showToast("场景已删除。");
  });
}

function addDemandRow(shape = "", liquid = "空", count = 1) {
  const row = document.createElement("div");
  row.className = "demandRow";
  row.innerHTML = `<input class="demandShape" placeholder="形状" value="${esc(shape)}">
    <select class="demandLiquid">
      <option${liquid === "空" ? " selected" : ""}>空</option>
      <option${liquid === "阴" ? " selected" : ""}>阴</option>
      <option${liquid === "阳" ? " selected" : ""}>阳</option>
    </select>
    <input class="demandCount" type="number" min="1" max="99" value="${count}">
    <button type="button" class="demandRemove ghost small">×</button>`;
  row.querySelector(".demandRemove").addEventListener("click", () => row.remove());
  $("demandRows").appendChild(row);
}

async function createOrder() {
  const rows = [...document.querySelectorAll("#demandRows .demandRow")];
  const demand = rows.map((row) => ({
    shape: row.querySelector(".demandShape").value.trim(),
    liquid: row.querySelector(".demandLiquid").value,
    count: Number(row.querySelector(".demandCount").value) || 0,
  })).filter((item) => item.shape);
  if (demand.length === 0) {
    showToast("至少需要一行需求。", true);
    return;
  }
  stopPlayback();
  await run(async () => {
    await applyResponse(await postState("/api/orders", { type: $("orderType").value, demand }));
    showToast("订单已创建。");
  });
}

async function applyResponse(next) {
  if (next.world) {
    state = next;
    lastSequence = next.sequence ?? 0;
    syncDrafts();
    render();
    return;
  }
  if (!state || !state.world) {
    await refresh();
    return;
  }
  if (next.delta) {
    if (next.sequence !== lastSequence + 1) {
      await refresh();
      return;
    }
    for (const zone of next.delta.zones) {
      const index = state.world.zones.findIndex((item) => item.id === zone.id);
      if (index >= 0) {
        state.world.zones[index] = zone;
      }
    }
  } else if (next.sequence !== lastSequence) {
    await refresh();
    return;
  }
  lastSequence = next.sequence;
  state.tick = next.tick;
  state.worldVersion = next.worldVersion ?? state.worldVersion;
  state.orders = next.orders;
  state.feasible = next.feasible;
  state.events = next.events;
  state.counters = next.counters;
  state.history = next.history;
  state.lastExecution = next.lastExecution;
  state.scheduler = next.scheduler ?? state.scheduler;
  state.frames = next.frames ?? state.frames;
  state.worldConfig = next.worldConfig ?? state.worldConfig;
  if (state.world) {
    state.world.version = next.worldVersion ?? state.world.version;
  }
  // 调度器、帧和世界版本可能在 delta 为空时仍然变化；观察面板必须刷新。
  renderLive();
}

async function refresh() {
  state = await getState();
  lastSequence = state.sequence ?? 0;
  syncDrafts();
  render();
}

/* ---------- init ---------- */

function init() {
  $("tickBtn").addEventListener("click", tick);
  $("resetBtn").addEventListener("click", resetScene);
  $("wbForm").addEventListener("submit", applyWorld);
  $("wbTabs").addEventListener("click", (event) => {
    const button = event.target.closest("[data-wb]");
    if (!button) {
      return;
    }
    saveCurrentDraft();
    workbenchTab = button.dataset.wb;
    populateWorkbenchForm();
  });
  $("addDemandBtn").addEventListener("click", () => addDemandRow());
  $("createOrderBtn").addEventListener("click", createOrder);
  $("placeBtn").addEventListener("click", placeJar);
  $("savePresetBtn").addEventListener("click", savePreset);
  $("presets").addEventListener("click", (event) => {
    const load = event.target.closest("[data-load]");
    if (load) {
      loadPreset(load.dataset.load);
      return;
    }
    const remove = event.target.closest("[data-delete]");
    if (remove) {
      deletePreset(remove.dataset.delete);
    }
  });
  $("history").addEventListener("click", (event) => {
    const button = event.target.closest("[data-history-delete]");
    if (button) {
      deleteHistory(Number(button.dataset.historyDelete));
    }
  });
  $("clearHistoryBtn").addEventListener("click", clearHistory);
  $("playbackBar").addEventListener("click", (event) => {
    const button = event.target.closest("[data-play]");
    if (!button) {
      return;
    }
    switch (button.dataset.play) {
      case "prev": stepPlayback(-1); break;
      case "next": stepPlayback(1); break;
      case "toggle": togglePlayback(); break;
      case "end": endPlayback(); break;
      case "live": returnLive(); break;
      default: break;
    }
  });
  $("playSpeed").addEventListener("change", () => {
    if (playback?.playing) {
      clearTimeout(playback.timer);
      schedulePlayback();
    }
  });
  $("libraryBtn").addEventListener("click", () => openLibrary("workbenches"));
  $("libraryClose").addEventListener("click", closeLibrary);
  $("libraryModal").addEventListener("click", (event) => {
    if (event.target.id === "libraryModal") {
      closeLibrary();
    }
  });
  $("libTabs").addEventListener("click", (event) => {
    const button = event.target.closest("[data-lib]");
    if (!button) {
      return;
    }
    libTab = button.dataset.lib;
    renderLibrary();
  });
  $("libSearch").addEventListener("input", () => {
    libQuery = $("libSearch").value;
    renderLibrary();
  });
  $("libBody").addEventListener("click", (event) => {
    const wb = event.target.closest("[data-wb-target]");
    if (wb) {
      applyWorkbenchPreset(wb.dataset.libId, wb.dataset.wbTarget);
      return;
    }
    const order = event.target.closest("[data-order-preset]");
    if (order) {
      applyOrderPreset(order.dataset.orderPreset);
      return;
    }
    const template = event.target.closest("[data-order-template]");
    if (template) {
      applyOrderTemplate(template.dataset.orderTemplate);
      return;
    }
    const accessory = event.target.closest("[data-accessory]");
    if (accessory) {
      applyAccessory(accessory.dataset.accessory);
      return;
    }
    const scenario = event.target.closest("[data-scenario]");
    if (scenario) {
      applyScenario(scenario.dataset.scenario);
    }
  });
  document.querySelector(".sandboxPanel").addEventListener("click", (event) => {
    const button = event.target.closest("[data-open-lib]");
    if (button) {
      openLibrary(button.dataset.openLib);
    }
  });
  $("quickScenarioBtn").addEventListener("click", () => applyScenario($("quickScenario").value));
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape") {
      closeLibrary();
    }
  });
  addDemandRow("长", "空", 1);
  loadCatalog().catch((error) => showToast(error.message, true));
  refresh().catch((error) => showToast(error.message, true));
}

init();
