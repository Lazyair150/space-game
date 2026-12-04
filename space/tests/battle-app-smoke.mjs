/* Browser smoke for the Application/Runtime prototype page. */
import { spawn } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { existsSync } from 'node:fs';

const SPACE = dirname(dirname(fileURLToPath(import.meta.url)));
const EDGE = process.env.EDGE_PATH || [
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
  '/usr/bin/microsoft-edge',
  '/usr/bin/google-chrome',
].find((path) => existsSync(path));
const PORT = Number(process.env.APP_CDP_PORT || 9346);
const SERVER_PORT = 5182;
const APP = process.env.APP_URL || `http://127.0.0.1:${SERVER_PORT}/battle-app.html?seed=12345`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
if (!EDGE) throw new Error('未找到 Edge/Chrome，请设置 EDGE_PATH。');

const userDataDir = await mkdtemp(join(tmpdir(), 'space-app-smoke-'));
const server = spawn(process.execPath, ['server.mjs', String(SERVER_PORT)], { cwd: SPACE, stdio: 'ignore' });
const edge = spawn(EDGE, [
  '--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--disable-gpu', '--no-first-run',
  `--remote-debugging-port=${PORT}`, `--user-data-dir=${userDataDir}`, 'about:blank',
]);
let socket;
try {
  let ready = false;
  for (let i = 0; i < 80; i += 1) {
    try {
      const response = await fetch(`http://127.0.0.1:${PORT}/json/version`);
      if (response.ok) { ready = true; break; }
    } catch {}
    await sleep(250);
  }
  if (!ready) throw new Error('DevTools 端口未就绪。');
  let serverReady = false;
  for (let i = 0; i < 80; i += 1) {
    try {
      const response = await fetch(`http://127.0.0.1:${SERVER_PORT}/health`);
      if (response.ok) { serverReady = true; break; }
    } catch {}
    await sleep(150);
  }
  if (!serverReady) throw new Error('Space 静态服务器未就绪。');
  const targetResponse = await fetch(`http://127.0.0.1:${PORT}/json/new?${encodeURIComponent(APP)}`, { method: 'PUT' });
  const target = await targetResponse.json();
  socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });
  let sequence = 0;
  const pending = new Map();
  socket.addEventListener('message', (event) => {
    const message = JSON.parse(event.data);
    if (!message.id || !pending.has(message.id)) return;
    const task = pending.get(message.id);
    pending.delete(message.id);
    if (message.error) task.reject(new Error(message.error.message));
    else task.resolve(message.result);
  });
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const id = ++sequence;
    pending.set(id, { resolve, reject });
    socket.send(JSON.stringify({ id, method, params }));
  });
  await send('Runtime.enable');
  let snapshot = null;
  for (let i = 0; i < 80; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `JSON.stringify({
        status: document.querySelector('#status')?.textContent,
        objectives: document.querySelector('#objectives')?.textContent,
        playerHud: document.querySelector('#player-hud')?.textContent,
        enemyHud: document.querySelector('#enemy-hud')?.textContent,
        width: document.querySelector('#battle-board')?.width,
        height: document.querySelector('#battle-board')?.height,
        title: document.title
      })`,
      returnByValue: true,
    });
    snapshot = JSON.parse(result.result.value);
    if (snapshot.width > 0 && /已装载/.test(snapshot.status || '')) break;
    await sleep(150);
  }
  if (!snapshot || snapshot.width <= 0 || !/已装载/.test(snapshot.status || '')
    || !/清除敌方单位/.test(snapshot.objectives || '')
    || !/船体/.test(snapshot.playerHud || '') || !(snapshot.enemyHud || '').length) {
    throw new Error(`Application prototype failed to initialize: ${JSON.stringify(snapshot)}`);
  }
  await send('Runtime.evaluate', {
    expression: `
      const select = document.querySelector('#skill-select');
      select.value = 'vent';
      select.dispatchEvent(new Event('change', { bubbles: true }));
      document.querySelector('#skill-mode').click();
      const canvas = document.querySelector('#battle-board');
      const rect = canvas.getBoundingClientRect();
      canvas.dispatchEvent(new MouseEvent('click', {
        clientX: rect.left + rect.width / 2,
        clientY: rect.top + rect.height / 2,
        bubbles: true
      }));
    `,
    returnByValue: true,
  });
  let skillPreview = null;
  for (let i = 0; i < 40; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `JSON.stringify({
        enabled: !document.querySelector('#release-skill')?.disabled,
        status: document.querySelector('#status')?.textContent
      })`,
      returnByValue: true,
    });
    skillPreview = JSON.parse(result.result.value);
    if (skillPreview.enabled) break;
    await sleep(100);
  }
  if (!skillPreview?.enabled) throw new Error(`Player skill preview failed: ${JSON.stringify(skillPreview)}`);
  await send('Runtime.evaluate', {
    expression: `document.querySelector('#release-skill').click()`,
    returnByValue: true,
  });
  let skillPlan = null;
  for (let i = 0; i < 40; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `document.querySelector('#status')?.textContent ?? ''`,
      returnByValue: true,
    });
    skillPlan = result.result.value;
    if (skillPlan.includes('已加入本轮计划')) break;
    await sleep(100);
  }
  if (!skillPlan?.includes('已加入本轮计划')) {
    throw new Error(`Player skill planning failed: ${skillPlan}`);
  }
  await send('Runtime.evaluate', {
    expression: `document.querySelector('#enemy-turn').click(); document.querySelector('#resolve-telegraph').click();`,
    returnByValue: true,
  });
  let roundResolution = null;
  for (let i = 0; i < 60; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `document.querySelector('#status')?.textContent ?? ''`,
      returnByValue: true,
    });
    roundResolution = result.result.value;
    if (roundResolution.includes('本轮双方移动、技能、近战与 Telegraph')) break;
    await sleep(100);
  }
  if (!roundResolution?.includes('本轮双方移动、技能、近战与 Telegraph')) {
    throw new Error(`WEGO round resolution failed: ${roundResolution}`);
  }
  await send('Runtime.evaluate', {
    expression: `document.querySelector('#refresh').click()`,
    returnByValue: true,
  });
  let transformStatus = '';
  for (let i = 0; i < 60; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `document.querySelector('#status')?.textContent ?? ''`,
      returnByValue: true,
    });
    transformStatus = result.result.value;
    if (transformStatus.includes('已装载')) break;
    await sleep(100);
  }
  if (!transformStatus.includes('已装载')) {
    throw new Error(`Application session refresh failed before transform: ${transformStatus}`);
  }
  await send('Runtime.evaluate', {
    expression: `document.querySelector('#transform-mode').click()`,
    returnByValue: true,
  });
  for (let i = 0; i < 40; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `document.querySelector('#status')?.textContent ?? ''`,
      returnByValue: true,
    });
    transformStatus = result.result.value;
    if (transformStatus.includes('形态切换为 mecha')) break;
    await sleep(100);
  }
  if (!transformStatus.includes('形态切换为 mecha')) {
    throw new Error(`Mecha transform command failed: ${transformStatus}`);
  }

  await send('Runtime.evaluate', {
    expression: `document.querySelector('#refresh').click()`,
    returnByValue: true,
  });
  let guardStatus = '';
  for (let i = 0; i < 60; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `document.querySelector('#status')?.textContent ?? ''`,
      returnByValue: true,
    });
    guardStatus = result.result.value;
    if (guardStatus.includes('已装载')) break;
    await sleep(100);
  }
  if (!guardStatus.includes('已装载')) {
    throw new Error(`Application session refresh failed before guard: ${guardStatus}`);
  }
  await send('Runtime.evaluate', {
    expression: `document.querySelector('#guard-action').click()`,
    returnByValue: true,
  });
  for (let i = 0; i < 40; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `document.querySelector('#status')?.textContent ?? ''`,
      returnByValue: true,
    });
    guardStatus = result.result.value;
    if (guardStatus.includes('已进入戒备')) break;
    await sleep(100);
  }
  if (!guardStatus.includes('已进入戒备')) {
    throw new Error(`Guard command failed: ${guardStatus}`);
  }

  snapshot.skillPreview = skillPreview.status;
  snapshot.skillPlan = skillPlan;
  snapshot.roundResolution = roundResolution;
  snapshot.transform = transformStatus;
  snapshot.guard = guardStatus;
  console.log(JSON.stringify({ ok: true, ...snapshot }));
} catch (error) {
  console.error(JSON.stringify({ ok: false, error: error.message }));
  process.exitCode = 1;
} finally {
  socket?.close();
  edge.kill();
  server.kill();
  await sleep(300);
  await rm(userDataDir, { recursive: true, force: true }).catch(() => {});
}
