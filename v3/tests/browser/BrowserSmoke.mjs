const baseUrl = "http://127.0.0.1:5080";

async function waitForPageTarget() {
  const deadline = Date.now() + 15_000;
  while (Date.now() < deadline) {
    try {
      const response = await fetch("http://127.0.0.1:9223/json/list");
      if (response.ok) {
        const targets = await response.json();
        const page = targets.find(target =>
          target.type === "page" && target.url.startsWith(baseUrl));
        if (page?.webSocketDebuggerUrl) return page.webSocketDebuggerUrl;
      }
    } catch {
      // Chrome may still be starting.
    }
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  throw new Error("Chrome did not expose the V3 page through DevTools.");
}

const endpoint = (await waitForPageTarget()).replace("localhost", "127.0.0.1");
console.log("Browser smoke: DevTools page target discovered.");
const socket = new WebSocket(endpoint);
await new Promise((resolve, reject) => {
  socket.addEventListener("open", resolve, { once: true });
  socket.addEventListener("error", reject, { once: true });
});
console.log("Browser smoke: DevTools WebSocket connected.");

let nextId = 0;
const pending = new Map();
socket.addEventListener("message", event => {
  const message = JSON.parse(event.data);
  if (message.id && pending.has(message.id)) {
    const { resolve, reject, timer } = pending.get(message.id);
    clearTimeout(timer);
    pending.delete(message.id);
    if (message.error) reject(new Error(message.error.message));
    else resolve(message);
  }
});

function send(method, params = {}) {
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      pending.delete(id);
      reject(new Error(`Chrome DevTools command timed out: ${method}`));
    }, 10_000);
    pending.set(id, { resolve, reject, timer });
    socket.send(JSON.stringify({ id, method, params }));
  });
}

async function evaluate(expression) {
  let lastError;
  for (let attempt = 0; attempt < 8; attempt++) {
    try {
      const response = await send("Runtime.evaluate", {
        expression,
        awaitPromise: true,
        returnByValue: true
      });
      if (response.result.exceptionDetails) {
        const message = response.result.exceptionDetails.text || "Browser evaluation failed.";
        if (/Execution context was destroyed|Cannot find context|Inspected target navigated/i.test(message)) {
          throw new Error(message);
        }
        throw new Error(message);
      }
      return response.result.result.value;
    } catch (error) {
      lastError = error;
      if (!/Execution context was destroyed|Cannot find context|Inspected target navigated/i.test(error?.message || "")) {
        throw error;
      }
      await new Promise(resolve => setTimeout(resolve, 250));
    }
  }
  throw new Error(`Browser page kept navigating after evaluation retries: ${lastError?.message || "unknown error"}`);
}

try {
  await send("Page.enable");
  await send("Runtime.enable");
  const boot = await evaluate(`(async () => {
    const deadline = Date.now() + 20_000;
    while (Date.now() < deadline) {
      const apiVersion = document.querySelector("#apiVersion")?.textContent || "";
      const worldId = document.querySelector("#worldId")?.textContent || "";
      if (apiVersion === "API 1.0.0-preview.20" && worldId !== "—" && worldId !== "") {
        return { apiVersion, worldId, title: document.title };
      }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    return {
      apiVersion: document.querySelector("#apiVersion")?.textContent || "",
      worldId: document.querySelector("#worldId")?.textContent || "",
      title: document.title
    };
  })()`);

  if (boot.apiVersion !== "API 1.0.0-preview.20" || boot.worldId === "—" || !boot.worldId) {
    throw new Error(`V3 browser boot did not load Runtime state: ${JSON.stringify(boot)}`);
  }

  console.log(`Browser smoke: V3 page booted (${boot.apiVersion}, World ${boot.worldId}).`);

  const setup = await evaluate(`(() => {
    document.querySelector('.nav[data-view="setup"]').click();
    return {
      selected: document.querySelector('.nav[data-view="setup"]').classList.contains("active"),
      visible: document.querySelector("#view-setup").classList.contains("active")
    };
  })()`);
  if (!setup.selected || !setup.visible) {
    throw new Error(`Setup navigation did not update the browser view: ${JSON.stringify(setup)}`);
  }

  console.log("Browser smoke: setup navigation verified.");

  const supply = await evaluate(`(() => {
    document.querySelector('.nav[data-view="supply"]').click();
    return {
      selected: document.querySelector('.nav[data-view="supply"]').classList.contains("active"),
      visible: document.querySelector("#view-supply").classList.contains("active")
    };
  })()`);
  if (!supply.selected || !supply.visible) {
    throw new Error(`Supply navigation did not update the browser view: ${JSON.stringify(supply)}`);
  }

  console.log(`Browser smoke passed: ${boot.title}; ${boot.apiVersion}; World ${boot.worldId}; setup/supply navigation.`);
} catch (error) {
  console.error("Browser smoke failed:", error?.stack || error);
  process.exitCode = 1;
} finally {
  socket.close();
}
